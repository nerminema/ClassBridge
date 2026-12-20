using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Interactive ebooks made from PDF materials. Server-side only, like the AI
// assistant: the pages run on the server, so no HTTP version is needed.
public interface IEbookGateway
{
    // Teacher
    Task<int> CreateAsync(int materialId);

    Task<EbookEditorView?> GetEditorAsync(int ebookId);

    Task<int> SaveFieldAsync(int ebookId, EbookFieldSave field);

    Task<bool> DeleteFieldAsync(int ebookId, int fieldId);

    Task SetPublishedAsync(int ebookId, bool published);

    Task ReprocessAsync(int ebookId);

    Task DeleteAsync(int ebookId);

    Task<List<EbookAttemptRow>> GetAttemptsAsync(int ebookId);

    // Marks the submitted answers again (one attempt, or all when null).
    Task<int> RecheckAsync(int ebookId, int? attemptId);

    Task<EbookAttemptMarking?> GetMarkingAsync(int attemptId);

    Task SaveMarksAsync(int attemptId, List<EbookMarkSave> marks);

    // Ebooks (and their pages) a teacher can pick in the homework form.
    Task<List<EbookOption>> GetOptionsAsync();

    // Makes the chosen pages homework for the lesson's group; returns the
    // assignment id.
    Task<int> CreateHomeworkAsync(int ebookId, EbookHomeworkRequest request);

    // Student. With a homework id only the teacher's chosen pages show.
    Task<EbookStudentView?> GetForStudentAsync(int ebookId, int? homeworkId = null);

    Task<EbookStudentView?> NewAttemptAsync(int ebookId);

    Task SaveAnswersAsync(int attemptId, Dictionary<int, string> answers);

    // A photo or PDF of the working for a written answer that allows it.
    Task<EbookAnswerFile> UploadAnswerFileAsync(int attemptId, int fieldId, string fileName, Stream content);

    Task RemoveAnswerFileAsync(int attemptId, int fieldId);

    Task<EbookStudentView?> SubmitAsync(int attemptId, Dictionary<int, string> answers);
}
