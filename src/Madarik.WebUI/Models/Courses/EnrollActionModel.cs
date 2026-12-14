namespace Madarik.WebUI.Models.Courses;

/// <summary>The "Enroll" action of the course page: a link, or (free course, signed in) one post straight to the classroom.</summary>
public sealed record EnrollActionModel(Guid CourseId, string Href, string Label, bool Direct, string CssClass);
