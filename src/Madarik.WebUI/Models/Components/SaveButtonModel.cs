namespace Madarik.WebUI.Models.Components;

/// <summary>The "Save for later" button of a course: icon only on a card, icon and text on the course page.</summary>
public sealed record SaveButtonModel(Guid CourseId, string Title, bool WithLabel = false);
