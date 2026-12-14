using System.Reflection;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Student;
using Madarik.Domain.Common;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Areas.Instructor.Controllers;
using Madarik.WebUI.Areas.Instructor.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Every successful curriculum edit changes the public course page (or sends it back for review): it must clear the "public" cache.
/// The clearing happens in the Application layer (PublicCacheInvalidationBehavior) for commands that carry IInvalidatesPublicCache,
/// so the test calls every POST action for real and checks that every command it sends carries the marker. A new POST action with no case here fails the test.
/// </summary>
public sealed class CurriculumCacheEvictionTests
{
    [Fact]
    public async Task EveryCurriculumPost_SendsACommandThatInvalidatesThePublicCache()
    {
        var sent = new List<object>();
        var controller = NewController(sent);
        var course = Guid.NewGuid();
        var id = Guid.NewGuid();
        var ct = CancellationToken.None;

        var calls = new Dictionary<string, Func<Task<IActionResult>>>
        {
            [nameof(CurriculumController.CreateSection)] = () => controller.CreateSection(
                new CreateSectionFormViewModel { CourseId = course, TitleEn = "Intro", TitleAr = "مقدمة" }, ct),
            [nameof(CurriculumController.UpdateSection)] = () => controller.UpdateSection(course, id, "Intro", "مقدمة", 1, null, ct),
            [nameof(CurriculumController.MoveLecture)] = () => controller.MoveLecture(course, id, MoveDirection.Down, null, ct),
            [nameof(CurriculumController.MoveSection)] = () => controller.MoveSection(course, id, MoveDirection.Down, null, ct),
            [nameof(CurriculumController.DeleteSection)] = () => controller.DeleteSection(course, id, ct),
            [nameof(CurriculumController.CreateLecture)] = () => controller.CreateLecture(
                new CreateLectureFormViewModel { CourseId = course, CourseSectionId = id, TitleEn = "One", TitleAr = "واحد" }, ct),
            [nameof(CurriculumController.UpdateLecture)] = () => controller.UpdateLecture(course, id, "One", "واحد", "05:00", null, false, null, ct),
            [nameof(CurriculumController.DeleteLecture)] = () => controller.DeleteLecture(course, id, ct),
            [nameof(CurriculumController.CreateQuizQuestion)] = () => controller.CreateQuizQuestion(
                course, id, "Quiz", "اختبار", "Q?", "س؟", "a", "b", "c", "d", 0, ct),
            [nameof(CurriculumController.UpdateQuizQuestion)] = () => controller.UpdateQuizQuestion(
                course, id, null, "Q?", "س؟", "a", "b", "c", "d", 0, null, ct),
            [nameof(CurriculumController.UpdateQuizSettings)] = () => controller.UpdateQuizSettings(
                course, id, "Quiz", "اختبار", 80, null, null, ct),
            [nameof(CurriculumController.DeleteQuizQuestion)] = () => controller.DeleteQuizQuestion(course, id, null, ct),
            [nameof(CurriculumController.CreateAttachment)] = () => controller.CreateAttachment(
                course, id, "Slides", "شرائح", "https://example.com/s.pdf", ct),
            [nameof(CurriculumController.DeleteAttachment)] = () => controller.DeleteAttachment(course, id, null, ct),
        };

        var postActions = typeof(CurriculumController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null)
            .Select(m => m.Name)
            .ToHashSet();
        Assert.Equal(postActions.Order(), calls.Keys.Order());

        foreach (var (name, call) in calls)
        {
            var before = sent.Count;
            var result = await call();

            Assert.IsType<RedirectToActionResult>(result);
            var commands = sent.Skip(before).Where(m => m.GetType().Name.EndsWith("Command", StringComparison.Ordinal)).ToList();
            Assert.True(commands.Count > 0 && commands.All(c => c is IInvalidatesPublicCache),
                $"{name} sent no command that invalidates the public cache ({string.Join(", ", commands.Select(c => c.GetType().Name))}).");
        }
    }

    private sealed class RecordingInvalidator : IPublicCacheInvalidator
    {
        public int Calls { get; private set; }
        public Task InvalidatePublicAsync(CancellationToken ct = default) { Calls++; return Task.CompletedTask; }
    }

    private sealed record Tagged : Mediator.IRequest<int>, IInvalidatesPublicCache;
    private sealed record TaggedResult : Mediator.IRequest<Result>, IInvalidatesPublicCache;
    private static readonly ILogger<PublicCacheInvalidationBehavior<Tagged, int>> TaggedLogger = NullLogger<PublicCacheInvalidationBehavior<Tagged, int>>.Instance;

    private sealed class FailingInvalidator : IPublicCacheInvalidator
    {
        public Task InvalidatePublicAsync(CancellationToken ct = default) => throw new InvalidOperationException("redis down");
    }
    private sealed record Untagged : Mediator.IRequest<int>;

    private sealed class TokenRecordingInvalidator : IPublicCacheInvalidator
    {
        public CancellationToken? Seen { get; private set; }
        public Task InvalidatePublicAsync(CancellationToken ct = default) { Seen = ct; ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }

    [Fact]
    public async Task AVisitorLeavingAfterTheSave_StillEvicts_AndGetsNoCancellationError()
    {
        using var left = new CancellationTokenSource();
        var invalidator = new TokenRecordingInvalidator();

        // The handler saved, then the request was aborted.
        var result = await new PublicCacheInvalidationBehavior<Tagged, int>(invalidator, TaggedLogger)
            .Handle(new Tagged(), left.Token, (_, _) => { left.Cancel(); return ValueTask.FromResult(3); });

        Assert.Equal(3, result);
        Assert.Equal(CancellationToken.None, invalidator.Seen);
    }

    [Fact]
    public async Task Behavior_Invalidates_OnlyAfterATaggedCommandSucceeds()
    {
        var invalidator = new RecordingInvalidator();

        await new PublicCacheInvalidationBehavior<Untagged, int>(invalidator, NullLogger<PublicCacheInvalidationBehavior<Untagged, int>>.Instance).Handle(new Untagged(), default, (_, _) => ValueTask.FromResult(1));
        Assert.Equal(0, invalidator.Calls);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new PublicCacheInvalidationBehavior<Tagged, int>(invalidator, TaggedLogger).Handle(new Tagged(), default,
                (_, _) => throw new InvalidOperationException("handler failed")));
        Assert.Equal(0, invalidator.Calls);

        Assert.Equal(7, await new PublicCacheInvalidationBehavior<Tagged, int>(invalidator, TaggedLogger).Handle(new Tagged(), default, (_, _) => ValueTask.FromResult(7)));
        Assert.Equal(1, invalidator.Calls);
    }

    [Fact]
    public async Task Behavior_SkipsFailedResults_AndSurvivesAFailingInvalidator()
    {
        var invalidator = new RecordingInvalidator();
        var resultBehavior = new PublicCacheInvalidationBehavior<TaggedResult, Result>(invalidator, NullLogger<PublicCacheInvalidationBehavior<TaggedResult, Result>>.Instance);
        await resultBehavior.Handle(new TaggedResult(), default, (_, _) => ValueTask.FromResult(Result.Failure("nope")));
        Assert.Equal(0, invalidator.Calls);
        await resultBehavior.Handle(new TaggedResult(), default, (_, _) => ValueTask.FromResult(Result.Success()));
        Assert.Equal(1, invalidator.Calls);

        var survivor = new PublicCacheInvalidationBehavior<Tagged, int>(new FailingInvalidator(), TaggedLogger);
        Assert.Equal(3, await survivor.Handle(new Tagged(), default, (_, _) => ValueTask.FromResult(3)));
    }

    [Fact]
    public async Task Behavior_SkipsNotFoundAndFailedAccountDeletion()
    {
        var invalidator = new RecordingInvalidator();

        await new PublicCacheInvalidationBehavior<DeleteCourseReviewCommand, string?>(invalidator, NullLogger<PublicCacheInvalidationBehavior<DeleteCourseReviewCommand, string?>>.Instance)
            .Handle(new DeleteCourseReviewCommand(Guid.NewGuid()), default, (_, _) => ValueTask.FromResult<string?>(null));
        Assert.Equal(0, invalidator.Calls);

        var deleteAccount = new PublicCacheInvalidationBehavior<DeleteMyAccountCommand, DeleteMyAccountResult>(invalidator, NullLogger<PublicCacheInvalidationBehavior<DeleteMyAccountCommand, DeleteMyAccountResult>>.Instance);
        await deleteAccount.Handle(new DeleteMyAccountCommand(), default, (_, _) => ValueTask.FromResult<DeleteMyAccountResult>(DeleteMyAccountOutcome.Failed));
        await deleteAccount.Handle(new DeleteMyAccountCommand(), default, (_, _) => ValueTask.FromResult<DeleteMyAccountResult>(DeleteMyAccountOutcome.NotAllowed));
        Assert.Equal(0, invalidator.Calls);

        await deleteAccount.Handle(new DeleteMyAccountCommand(), default, (_, _) => ValueTask.FromResult<DeleteMyAccountResult>(DeleteMyAccountOutcome.Done));
        Assert.Equal(1, invalidator.Calls);
    }

    /// <summary>Controllers no longer touch the output cache: invalidation lives with the commands.</summary>
    [Fact]
    public void Controllers_DoNotEvictTheOutputCacheThemselves()
    {
        var dir = RepoPaths.Root;
        var offenders = Directory.EnumerateFiles(Path.Combine(dir!, "src", "Madarik.WebUI"), "*Controller.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("IOutputCacheStore", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(offenders);
    }

    private static CurriculumController NewController(List<object> sent)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(o => o.ResourcesPath = "Resources");
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };

        var sender = RecordingProxy<Mediator.ISender>.Create(
            sent, respond: request => request is Madarik.Application.Features.Classroom.Commands.AddQuizQuestionToSectionCommand
                ? Result.Success(Guid.NewGuid())
                : null);

        return new CurriculumController(
            sender,
            RecordingProxy<ICurrentUser>.Create([]))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NullTempDataProvider()),
            Url = RecordingProxy<IUrlHelper>.Create([])
        };
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
