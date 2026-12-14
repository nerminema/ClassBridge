namespace ClassBridge.Client.Contracts;

// One result of the top search bar. Kind is "user", "group" or "lesson";
// Note says what a user is, or which group a lesson belongs to.
public sealed record SearchHit(string Kind, string Title, string? Note, string Url);
