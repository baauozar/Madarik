namespace Madarik.Infrastructure.Persistence;

/// <summary>
/// Follow-up to the OneInstructorProfilePerAccount migration. That migration set a second profile of one account aside
/// (IsDeleted = 1) before the unique index, but left its courses on it (they vanished from the instructor's area and the
/// catalogue) and left DeletedAtUtc empty. This repair:
/// 1. moves every course of a set-aside profile to the live profile of the same account;
/// 2. recomputes the live profile's average rating from the reviews it now owns (as CourseReviewStats does);
/// 3. stamps the set-aside profiles as deleted by this migration.
/// A set-aside profile is one that is deleted with no deletion time while its account has a live profile; the interceptor
/// always stamps a time, so only that migration produced such rows. Plain SQL that SQL Server and SQLite both run, so a test
/// can apply it to the SQLite schema; the <c>utcNow</c> argument of <see cref="Sql"/> is the provider's "now in UTC" expression.
/// </summary>
public static class SetAsideProfileRepair
{
    private const string SetAside = """
        SELECT s.[Id] FROM [InstructorProfiles] s
        WHERE s.[IsDeleted] = 1 AND s.[DeletedAtUtc] IS NULL AND s.[ApplicationUserId] IS NOT NULL
          AND EXISTS (SELECT 1 FROM [InstructorProfiles] k WHERE k.[IsDeleted] = 0 AND k.[ApplicationUserId] = s.[ApplicationUserId])
        """;

    public static string Sql(string utcNow) => $"""
        UPDATE [InstructorProfiles]
        SET [AverageRating] = COALESCE((
                SELECT ROUND(AVG(CAST(r.[Rating] AS DECIMAL(9, 4))), 2)
                FROM [CourseReviews] r
                INNER JOIN [Courses] c ON c.[Id] = r.[CourseId]
                WHERE r.[IsDeleted] = 0 AND c.[IsDeleted] = 0
                  AND (c.[InstructorProfileId] = [InstructorProfiles].[Id]
                       OR c.[InstructorProfileId] IN (
                           SELECT s.[Id] FROM [InstructorProfiles] s
                           WHERE s.[ApplicationUserId] = [InstructorProfiles].[ApplicationUserId] AND s.[Id] IN ({SetAside})))), 0)
        WHERE [IsDeleted] = 0 AND [ApplicationUserId] IN (
            SELECT s2.[ApplicationUserId] FROM [InstructorProfiles] s2 WHERE s2.[Id] IN ({SetAside}));

        UPDATE [Courses]
        SET [InstructorProfileId] = (
            SELECT k.[Id] FROM [InstructorProfiles] k
            WHERE k.[IsDeleted] = 0 AND k.[ApplicationUserId] = (
                SELECT s.[ApplicationUserId] FROM [InstructorProfiles] s WHERE s.[Id] = [Courses].[InstructorProfileId]))
        WHERE [InstructorProfileId] IN ({SetAside});

        UPDATE [InstructorProfiles]
        SET [DeletedAtUtc] = {utcNow}, [DeletedBy] = 'migration:MoveCoursesOffSetAsideProfiles'
        WHERE [Id] IN ({SetAside});
        """;
}
