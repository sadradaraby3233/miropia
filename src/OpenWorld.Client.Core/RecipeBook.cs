using System.Text.Json;
using OpenWorld.Shared;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;

namespace OpenWorld.Client;

public static class RecipeBook
{
    public static RecipeEntry[]? Read(JsonElement packet)
    {
        if (packet.ValueKind != JsonValueKind.Object || !packet.TryGetProperty("book", out var book)) return null;
        try
        {
            return book.Deserialize<RecipeEntry[]>()?.Where(recipe => recipe is not null &&
                !string.IsNullOrWhiteSpace(recipe.Id) && !string.IsNullOrWhiteSpace(recipe.Name) && recipe.Makes > 0 &&
                recipe.Ingredients is not null && recipe.Ingredients.All(need => need is not null &&
                    !string.IsNullOrWhiteSpace(need.Name) && need.Required > 0 && need.InBag >= 0)).ToArray();
        }
        catch (JsonException) { return null; }
    }

    public static bool CanMake(RecipeEntry recipe) => recipe.Ingredients.All(need => need.InBag >= need.Required);

    public static string Detail(RecipeEntry recipe)
    {
        string ingredients = string.Join(". ", recipe.Ingredients.Select(need =>
            $"{need.Name}: need {need.Required}, in bag {need.InBag}" +
            (need.InBag < need.Required ? $", missing {need.Required - need.InBag}" : "")));
        return $"{recipe.Name}. Makes {recipe.Makes}. {ingredients}.";
    }
    public static string CategoryOf(RecipeEntry entry) => string.IsNullOrWhiteSpace(entry.Category) ? "Other" : entry.Category;

    public static string[] ReadingLines(RecipeEntry entry)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Resources)) lines.Add("Gather from scratch: " + entry.Resources + ".");
        lines.Add("To assemble " + entry.Name + ": " + string.Join(", ", entry.Ingredients.Select(need => $"{need.Required} {need.Name}")) + ".");
        int number = 1;
        foreach (string step in entry.Steps ?? []) lines.Add($"Step {number++}. {step}");
        lines.Add($"Final result: {entry.Makes} {entry.Name}.");
        return lines.ToArray();
    }

    public static AudioForm CreateForm(RecipeEntry[] entries, SpeechOutput speech)
    {
        var form = new AudioForm(speech) { Title = "Crafting book" };
        var names = entries.Select(CategoryOf).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        var categories = form.AddList("Categories. Up or Down to browse", names);
        var recipes = form.AddList("Recipes. Enter to open the selected recipe");
        var details = form.AddList("Recipe details. Up or Down to read each line", ["Select a recipe and press Enter first."]);
        form.AddButton("Close book", isCancel: true);
        RecipeEntry[] visible = [];
        void UpdateCategory()
        {
            visible = entries.Where(r => CategoryOf(r) == categories.SelectedItem).ToArray();
            recipes.Items.Clear();
            recipes.Items.AddRange(visible.Select(r => r.Name));
            recipes.SelectedIndex = visible.Length > 0 ? 0 : -1;
            details.Items.Clear(); details.Items.Add("Select a recipe and press Enter first.");
            details.SelectedIndex = 0;
        }
        UpdateCategory();
        form.SelectionChanged += list => { if (list == categories) UpdateCategory(); };
        recipes.ActivateSelection = index =>
        {
            if (index < 0 || index >= visible.Length) return;
            details.Items.Clear(); details.Items.AddRange(ReadingLines(visible[index])); details.SelectedIndex = 0;
            speech.Say("Recipe opened. Tab to details.", SpeechPriority.Response);
        };
        return form;
    }
}
