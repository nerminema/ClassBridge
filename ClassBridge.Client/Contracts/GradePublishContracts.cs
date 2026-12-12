namespace ClassBridge.Client.Contracts;

public sealed class PublishGradesRequest
{
    public List<int> AttemptIds { get; set; } = [];
    public List<int> SubmissionIds { get; set; } = [];
}