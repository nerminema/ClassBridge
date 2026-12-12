using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IMaterialGateway
{
    Task<List<MaterialListItem>> GetMaterialsAsync(int lessonId);

    Task<MaterialListItem> UploadMaterialAsync(
        int lessonId,
        string? title,
        string fileName,
        Stream content);

    Task<MaterialListItem> UpdateMaterialAsync(
        int id,
        UpdateMaterialRequest request);

    Task DeleteMaterialAsync(int id);
}