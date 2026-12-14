namespace Madarik.WebUI.Models;

/// <summary>
/// A refused edit made in a row's own form (one of many on the page, all with the same field names): the page renders
/// again with that row's form open, what was typed and the reasons. Kept apart from ModelState so the shared create forms
/// on the same page do not pick up the row's values.
/// </summary>
public sealed record InlineEditState(Guid ItemId, IReadOnlyDictionary<string, string> Values, IReadOnlyList<string> Errors)
{
    public const string Key = "Madarik.InlineEdit";

    public bool IsFor(Guid itemId) => itemId == ItemId;

    public string? Value(Guid itemId, string name, string? saved)
        => IsFor(itemId) && Values.TryGetValue(name, out var typed) ? typed : saved;

    // An unticked checkbox is not posted, so for the edited row "absent" means unticked.
    public bool Checked(Guid itemId, string name, bool saved)
        => IsFor(itemId) ? Values.ContainsKey(name) : saved;
}

/// <summary>
/// A refused curriculum builder form (lesson, section, quiz question or file): which kind and mode, which section or lesson
/// it belongs to, what was typed and the reasons. Serialised into the page for Scripts/builder.js to open the form again.
/// </summary>
public sealed record BuilderReopen(string Kind, string Mode, string Owner, IReadOnlyDictionary<string, string> Typed, IReadOnlyList<string> Reasons)
{
    public const string Key = "Madarik.BuilderReopen";
}
