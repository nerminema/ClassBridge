using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;

namespace ClassBridge.Services;

// Keeps uploaded files (lesson materials, homework files, profile pictures)
// as bytes in the StoredFiles table instead of on disk.
//
// Large files never sit in memory whole: uploads are appended in 4 MB chunks
// with UPDATE ... .WRITE, and downloads read 1 MB pieces with SUBSTRING
// through a seekable stream, so browsers can still seek inside a video.
//
// Limits to know about:
// - one file can be at most 2 GB (SQL Server's varbinary(max) limit);
// - SQL Server Express caps the whole database at 10 GB, and every file
//   counts towards it. When it is full, uploads fail with a clear message.
public sealed class DbFileStore
{
    // The largest value varbinary(max) can hold: 2^31 - 1 bytes (about 2 GB).
    public const long MaxFileBytes = int.MaxValue;

    public const string MaterialsArea = "materials";
    public const string AssignmentsArea = "assignments";
    public const string HomeworkArea = "homework";
    public const string ProfilePicturesArea = "profile-pictures";
    public const string EbooksArea = "ebooks";

    private const int WriteChunkBytes = 4 * 1024 * 1024;

    private readonly string _connectionString;

    public DbFileStore(IConfiguration configuration)
        : this(configuration.GetConnectionString("DefaultConnection")
               ?? throw new InvalidOperationException(
                   "Connection string 'DefaultConnection' is missing."))
    {
    }

    public DbFileStore(string connectionString)
    {
        _connectionString = connectionString;
    }

    // The stored names are ours, but never trust a path blindly: only the
    // last segment is used.
    public static string Key(string area, int? workspaceId, string name)
    {
        var file = Path.GetFileName(name ?? string.Empty);

        return workspaceId is int id
            ? $"{area}/{id}/{file}"
            : $"{area}/{file}";
    }

    // Copies the upload into the database and returns its size. Throws a
    // ValidationException with tooBigMessage as soon as it passes maxBytes,
    // and removes the partial row on any failure. An empty upload is stored
    // as 0 bytes: the caller decides whether that is allowed.
    public async Task<long> SaveAsync(
        string key,
        Stream content,
        long maxBytes,
        string tooBigMessage,
        CancellationToken cancellationToken = default)
    {
        maxBytes = Math.Min(maxBytes, MaxFileBytes);

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        long id;

        try
        {
            await using (var insert = new SqlCommand(
                             "INSERT INTO StoredFiles ([Key], [Length], [Content], [CreatedAtUtc]) " +
                             "OUTPUT INSERTED.Id VALUES (@key, -1, 0x, SYSUTCDATETIME());",
                             connection))
            {
                insert.Parameters.Add("@key", SqlDbType.NVarChar, 300).Value = key;
                id = (long)(await insert.ExecuteScalarAsync(cancellationToken))!;
            }
        }
        catch (SqlException exception) when (IsStorageFull(exception))
        {
            throw StorageFull();
        }

        try
        {
            var buffer = new byte[WriteChunkBytes];
            long total = 0;

            await using var append = new SqlCommand(
                "UPDATE StoredFiles SET [Content].WRITE(@chunk, NULL, NULL) WHERE Id = @id;",
                connection);

            // No timeout per chunk: a slow disk must not fail a big upload.
            append.CommandTimeout = 0;

            var chunk = append.Parameters.Add("@chunk", SqlDbType.VarBinary, -1);
            append.Parameters.Add("@id", SqlDbType.BigInt).Value = id;

            while (true)
            {
                var filled = 0;
                int read;

                while (filled < buffer.Length &&
                       (read = await content.ReadAsync(
                           buffer.AsMemory(filled),
                           cancellationToken)) > 0)
                {
                    filled += read;
                }

                if (filled == 0)
                {
                    break;
                }

                total += filled;

                if (total > maxBytes)
                {
                    throw new ValidationException(tooBigMessage);
                }

                // Size limits the bytes sent, so the buffer is not copied.
                chunk.Value = buffer;
                chunk.Size = filled;

                await append.ExecuteNonQueryAsync(cancellationToken);

                if (filled < buffer.Length)
                {
                    break;
                }
            }

            await using (var finish = new SqlCommand(
                             "UPDATE StoredFiles SET [Length] = @length WHERE Id = @id;",
                             connection))
            {
                finish.Parameters.Add("@length", SqlDbType.BigInt).Value = total;
                finish.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
                await finish.ExecuteNonQueryAsync(cancellationToken);
            }

            return total;
        }
        catch (Exception exception)
        {
            // The connection may be broken (or the request cancelled), so
            // clean up on a fresh one.
            await DeleteByIdAsync(id);

            if (exception is SqlException sql && IsStorageFull(sql))
            {
                throw StorageFull();
            }

            throw;
        }
    }

    // Null when there is no complete file with this key. The caller must
    // dispose the stream (ASP.NET does when it is returned in a FileResult).
    public Stream? Open(string key)
    {
        var connection = new SqlConnection(_connectionString);

        try
        {
            connection.Open();

            using var find = new SqlCommand(
                "SELECT Id, [Length] FROM StoredFiles WHERE [Key] = @key AND [Length] >= 0;",
                connection);
            find.Parameters.Add("@key", SqlDbType.NVarChar, 300).Value = key;

            using var reader = find.ExecuteReader(CommandBehavior.SingleRow);

            if (!reader.Read())
            {
                connection.Dispose();
                return null;
            }

            var id = reader.GetInt64(0);
            var length = reader.GetInt64(1);

            return new DbFileReadStream(connection, id, length);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public bool Exists(string key)
    {
        using var connection = new SqlConnection(_connectionString);
        connection.Open();

        using var find = new SqlCommand(
            "SELECT COUNT_BIG(*) FROM StoredFiles WHERE [Key] = @key AND [Length] >= 0;",
            connection);
        find.Parameters.Add("@key", SqlDbType.NVarChar, 300).Value = key;

        return (long)find.ExecuteScalar()! > 0;
    }

    // Removing a file never fails the caller: the row that pointed to it is
    // already gone, and a leftover file is harmless.
    public void TryDelete(string key)
    {
        try
        {
            using var connection = new SqlConnection(_connectionString);
            connection.Open();

            using var delete = new SqlCommand(
                "DELETE FROM StoredFiles WHERE [Key] = @key;",
                connection);
            delete.Parameters.Add("@key", SqlDbType.NVarChar, 300).Value = key;
            delete.ExecuteNonQuery();
        }
        catch (SqlException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    // Uploads cut off by a crash or restart leave a row with Length -1.
    public async Task<int> RemoveUnfinishedAsync(
        TimeSpan olderThan,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var delete = new SqlCommand(
            "DELETE FROM StoredFiles WHERE [Length] < 0 AND CreatedAtUtc < @before;",
            connection);
        delete.Parameters.Add("@before", SqlDbType.DateTime2).Value =
            DateTime.UtcNow - olderThan;

        return await delete.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task DeleteByIdAsync(long id)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var delete = new SqlCommand(
                "DELETE FROM StoredFiles WHERE Id = @id;",
                connection);
            delete.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
            await delete.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // Left as Length -1; RemoveUnfinishedAsync clears it later.
        }
    }

    // 1101/1105: no room left in the database or filegroup (for example the
    // 10 GB cap of SQL Server Express). 9002: the transaction log is full.
    private static bool IsStorageFull(SqlException exception) =>
        exception.Errors.Cast<SqlError>().Any(error =>
            error.Number is 1101 or 1105 or 9002);

    private static ValidationException StorageFull() =>
        new("File storage is full, so this file could not be saved. " +
            "Delete old lesson videos or materials, or ask the administrator for more space.");
}

// A read-only, seekable view of one StoredFiles row. Reads fetch 1 MB pieces
// with SUBSTRING, so seeking in a video only reads the part being watched.
public sealed class DbFileReadStream : Stream
{
    private const int ReadChunkBytes = 1024 * 1024;

    private readonly SqlConnection _connection;
    private readonly long _id;
    private readonly long _length;

    private byte[] _buffer = [];
    private long _bufferStart;
    private long _position;

    public DbFileReadStream(SqlConnection connection, long id, long length)
    {
        _connection = connection;
        _id = id;
        _length = length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> destination)
    {
        if (!Buffered())
        {
            if (_position >= _length)
            {
                return 0;
            }

            Fill(FetchCommand().ExecuteScalar());
        }

        return CopyOut(destination);
    }

    public override Task<int> ReadAsync(
        byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(
        Memory<byte> destination,
        CancellationToken cancellationToken = default)
    {
        if (!Buffered())
        {
            if (_position >= _length)
            {
                return 0;
            }

            // A video player cancels its requests all the time (seeking,
            // pausing, moving on). The reader is gone, so end the stream
            // quietly instead of throwing - an exception here would also stop
            // the Visual Studio debugger on every cancelled request.
            if (cancellationToken.IsCancellationRequested)
            {
                return 0;
            }

            try
            {
                await using var command = FetchCommand();
                Fill(await command.ExecuteScalarAsync(cancellationToken));
            }
            catch (Exception exception) when (
                cancellationToken.IsCancellationRequested &&
                exception is OperationCanceledException or InvalidOperationException or Microsoft.Data.SqlClient.SqlException)
            {
                return 0;
            }
        }

        return CopyOut(destination.Span);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connection.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        await base.DisposeAsync();
    }

    private bool Buffered() =>
        _position >= _bufferStart &&
        _position < _bufferStart + _buffer.Length;

    private SqlCommand FetchCommand()
    {
        var count = (int)Math.Min(ReadChunkBytes, _length - _position);

        var command = new SqlCommand(
            "SELECT SUBSTRING([Content], @start, @count) FROM StoredFiles WHERE Id = @id;",
            _connection);

        // SQL positions start at 1.
        command.Parameters.Add("@start", SqlDbType.BigInt).Value = _position + 1;
        command.Parameters.Add("@count", SqlDbType.BigInt).Value = count;
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = _id;

        return command;
    }

    private void Fill(object? result)
    {
        // The row vanished (file deleted while it was being read).
        _buffer = result as byte[]
                  ?? throw new IOException("The file is no longer available.");
        _bufferStart = _position;
    }

    private int CopyOut(Span<byte> destination)
    {
        var offset = (int)(_position - _bufferStart);
        var count = Math.Min(destination.Length, _buffer.Length - offset);

        _buffer.AsSpan(offset, count).CopyTo(destination);
        _position += count;

        return count;
    }
}
