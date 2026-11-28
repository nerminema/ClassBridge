namespace ClassBridge.Configuration;

public class EmailSettings
{
    public const string SectionName =
        "EmailSettings";

    public string Host { get; set; } =
        "smtp.gmail.com";

    public int Port { get; set; } = 587;

    public bool UseSsl { get; set; } = true;

    public string SenderName { get; set; } =
        "Nermine Ibrahim";

    public string SenderEmail { get; set; } =
        string.Empty;

    public string Username { get; set; } =
        string.Empty;
    public bool Enabled { get; set; } = true;
    public string Password { get; set; } =
        string.Empty;
    public string AdminEmail { get; set; } = string.Empty;
}
