using App.Controllers;
using App.Data;
using App.Domain.Services;
using App.Models.Calendars;
using FluentAssertions;
using FYCalendar.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace App.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class EventChangeControllerTests {
    private static readonly DateTime Start = new(2026, 11, 9, 15, 0, 0);

    [Fact]
    public async Task 変更画面は現地時刻と同じ利用者のカレンダーを表示する() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendarId, id) = await CreateEventAsync(context);
        var ownerId = (await context.UserCalendars.SingleAsync()).UserId;
        var calendarService = new UserCalendarService(context);
        var second = await calendarService.CreateAsync(ownerId, "別の個人予定", "UTC");
        var otherUser = await new UserService(context).CreateAsync("別人");
        await calendarService.CreateAsync(otherUser.Id, "別人の予定");

        var result = (await Controller(context).EditEvent(id, CancellationToken.None)).Should().BeOfType<ViewResult>().Subject;

        var model = result.Model.Should().BeOfType<EditEventViewModel>().Subject;
        model.Id.Should().Be(id);
        model.DataVersion.Should().Be(1);
        model.StartsAtLocal.Should().Be(Start);
        model.EndsAtLocal.Should().Be(Start.AddMinutes(1));
        model.CalendarOptions.Select(option => option.Value).Should().Equal(second.Id.ToString(), calendarId.ToString());
    }

    [Fact]
    public async Task カレンダーの時差が変わっても変更画面は同じ瞬間を示す() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (_, id) = await CreateEventAsync(context);
        (await context.UserCalendars.SingleAsync()).TimeZoneId = "UTC";
        await context.SaveChangesAsync();

        var result = (await Controller(context).EditEvent(id, CancellationToken.None)).Should().BeOfType<ViewResult>().Subject;

        result.Model.Should().BeOfType<EditEventViewModel>().Which.StartsAtLocal.Should().Be(Start.AddHours(-9));
    }

    [Fact]
    public async Task 変更後は一覧へ戻り入力不正では入力内容を保持する() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendarId, id) = await CreateEventAsync(context);
        var controller = Controller(context);
        var model = new EditEventViewModel { UserCalendarId = calendarId, DataVersion = 1, Title = "変更後", StartsAtLocal = Start };

        var result = (await controller.EditEvent(id, model, CancellationToken.None)).Should().BeOfType<RedirectToActionResult>().Subject;

        result.ActionName.Should().Be(nameof(CalendarsController.Events));
        controller.TempData["SuccessMessage"].Should().Be("「変更後」を変更しました。");
        var invalidController = Controller(context);
        var invalid = new EditEventViewModel { DataVersion = 2, UserCalendarId = calendarId, Description = "保持する説明" };
        invalidController.ModelState.AddModelError(nameof(invalid.Title), "件名を入力してください。");
        (await invalidController.EditEvent(id, invalid, CancellationToken.None)).Should().BeOfType<ViewResult>().Which.Model.Should().BeSameAs(invalid);
        invalid.CalendarOptions.Should().NotBeEmpty();
        invalid.Description.Should().Be("保持する説明");
        (await context.Events.AsNoTracking().SingleAsync()).DataVersion.Should().Be(2);
    }

    [Fact]
    public async Task 古い変更画面は入力を保持して開き直しを案内する() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendarId, id) = await CreateEventAsync(context);
        await Service(context).UpdateAsync(id, 1, new(calendarId, "最新の件名", Start));
        var controller = Controller(context);
        var model = new EditEventViewModel { DataVersion = 1, UserCalendarId = calendarId, Title = "入力中の件名", StartsAtLocal = Start };

        var result = (await controller.EditEvent(id, model, CancellationToken.None)).Should().BeOfType<ViewResult>().Subject;

        result.Model.Should().BeSameAs(model);
        model.HasConcurrencyConflict.Should().BeTrue();
        model.Title.Should().Be("入力中の件名");
        model.CalendarOptions.Should().NotBeEmpty();
        controller.ModelState[string.Empty]!.Errors.Should().ContainSingle();
        (await context.Events.AsNoTracking().SingleAsync()).Title.Should().Be("最新の件名");
    }

    [Fact]
    public async Task 古い取消画面は最新内容の再確認を求める() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendarId, id) = await CreateEventAsync(context);
        await Service(context).UpdateAsync(id, 1, new(calendarId, "最新の件名", Start));

        var result = (await Controller(context).CancelEvent(id, new CancelEventViewModel { DataVersion = 1 }, CancellationToken.None))
            .Should().BeOfType<ViewResult>().Subject;

        var model = result.Model.Should().BeOfType<CancelEventViewModel>().Subject;
        model.Title.Should().Be("最新の件名");
        model.DataVersion.Should().Be(1);
        model.HasConcurrencyConflict.Should().BeTrue();
        (await context.Events.AsNoTracking().SingleAsync()).Status.Should().Be("active");
    }

    [Fact]
    public async Task 取消前に確認画面を表示し取消後は状態を一覧に表示する() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (_, id) = await CreateEventAsync(context);
        var controller = Controller(context);

        var get = (await controller.CancelEvent(id, CancellationToken.None)).Should().BeOfType<ViewResult>().Subject;

        get.Model.Should().BeOfType<CancelEventViewModel>().Which.StartsAt.Hour.Should().Be(15);
        (await context.Events.AsNoTracking().SingleAsync()).Status.Should().Be("active");
        var post = (await controller.CancelEvent(id, new CancelEventViewModel { DataVersion = 1 }, CancellationToken.None))
            .Should().BeOfType<RedirectToActionResult>().Subject;
        post.ActionName.Should().Be(nameof(CalendarsController.Events));
        var list = (await controller.Events(CancellationToken.None)).Should().BeOfType<ViewResult>().Subject.Model
            .Should().BeAssignableTo<IReadOnlyList<EventListItemViewModel>>().Subject;
        list.Should().ContainSingle().Which.StatusLabel.Should().Be("取消済み");
        list[0].CanChange.Should().BeFalse();
        (await controller.EditEvent(id, CancellationToken.None)).Should().BeOfType<RedirectToActionResult>();
    }

    [Fact]
    public async Task 存在しない予定の変更と取消は404を返す() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var controller = Controller(context);

        (await controller.EditEvent(long.MaxValue, CancellationToken.None)).Should().BeOfType<NotFoundResult>();
        (await controller.CancelEvent(long.MaxValue, CancellationToken.None)).Should().BeOfType<NotFoundResult>();
        (await controller.EditEvent(long.MaxValue, new EditEventViewModel(), CancellationToken.None)).Should().BeOfType<NotFoundResult>();
        (await controller.CancelEvent(long.MaxValue, new CancelEventViewModel(), CancellationToken.None)).Should().BeOfType<NotFoundResult>();
    }

    private static OneTimeEventService Service(AppDbContext context) => new(context, new FixedTimeProvider());

    private static async Task<(long CalendarId, long Id)> CreateEventAsync(AppDbContext context) {
        var user = await new UserService(context).CreateAsync("所有者");
        var calendar = await new UserCalendarService(context).CreateAsync(user.Id, "個人の予定");
        var result = await Service(context).RegisterAsync(new(calendar.Id, "変更前", Start));
        return (calendar.Id, result.EventId!.Value);
    }

    private static CalendarsController Controller(AppDbContext context) {
        var httpContext = new DefaultHttpContext();
        return new CalendarsController(new UserService(context), new UserCalendarService(context),
            new TeamService(context), new TeamCalendarService(context), Service(context)) {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new MemoryTempDataProvider())
        };
    }

    private sealed class FixedTimeProvider : TimeProvider {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 8, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class MemoryTempDataProvider : ITempDataProvider {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
