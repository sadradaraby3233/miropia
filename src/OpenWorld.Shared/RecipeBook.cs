namespace OpenWorld.Shared;

/// <summary>A read-only view of the server's recipes and the bag at query time.</summary>
public sealed record RecipeNeed(string Name, int Required, int InBag);
public sealed record RecipeEntry(string Id, string Name, int Makes, RecipeNeed[] Ingredients,
    string Category = "Other", string[]? Steps = null, string? Resources = null);
