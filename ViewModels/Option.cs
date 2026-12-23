namespace Giorgio.ViewModels;

/// <summary>Pozycja listy wyboru: wartość i jej nazwa w interfejsie.</summary>
public sealed record Option<T>(T Value, string Label);
