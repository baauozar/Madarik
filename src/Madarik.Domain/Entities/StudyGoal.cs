using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

/// <summary>
/// A student's weekly goal: how many study days (UTC days with at least one completed lesson) they aim for in the last
/// seven days. One row per account, created on the first change; without a row the goal is
/// <see cref="DefaultDays"/>.
/// </summary>
public sealed class StudyGoal : BaseEntity, IHardDeletable
{
    public const int MinDays = 3;
    public const int MaxDays = 7;
    public const int DefaultDays = 3;

    public string StudentUserId { get; private set; } = string.Empty;
    public int DaysPerWeek { get; private set; } = DefaultDays;

    private StudyGoal() { }

    public StudyGoal(string studentUserId, int daysPerWeek)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);
        StudentUserId = studentUserId;
        Change(daysPerWeek);
    }

    public void Change(int daysPerWeek)
    {
        if (daysPerWeek is < MinDays or > MaxDays)
            throw new BusinessRuleException("Pick a number from 3 to 7.", "اختر رقماً من 3 إلى 7.");
        DaysPerWeek = daysPerWeek;
    }
}
