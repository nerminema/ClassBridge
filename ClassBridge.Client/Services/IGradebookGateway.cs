using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGradebookGateway
{
    Task<List<GradebookRow>> GetAsync();
}