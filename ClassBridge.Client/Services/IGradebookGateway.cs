using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGradebookGateway
{
    // Null: the whole workspace.
    Task<List<GradebookRow>> GetAsync(int? groupId = null);
}