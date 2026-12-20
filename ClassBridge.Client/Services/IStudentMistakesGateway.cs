using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IStudentMistakesGateway
{
    Task<StudentMistakesResponse> GetMistakesAsync();

    // Asks the AI for the focus note. Only question wording and lesson names are sent, never who the student is.
    Task<StudentMistakesResponse> GetNoteAsync();
}
