using App.Data;
using App.Data.Entities;
using App.Domain.Exceptions;
using App.Domain.Services;
using FluentAssertions;
using FYCalendar.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace App.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class OneTimeEventChangeServiceTests {
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Start = new(2026, 11, 9, 15, 0, 0);

    [Fact]
    public async Task 自分自身は重複とせず定義と発生データを変更する() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var original = await context.Events.AsNoTracking().SingleAsync();
        var scheduleId = (await context.EventSchedules.AsNoTracking().SingleAsync()).Id;
        var occurrenceId = (await context.EventOccurrences.AsNoTracking().SingleAsync()).Id;

        var result = await Service(context, Now.AddHours(1)).UpdateAsync(id, 1,
            new(calendar.Id, "  変更した予定  ", Start, Description: " 新しい説明 "));

        result.RequiresConfirmation.Should().BeFalse();
        result.EventId.Should().Be(id);
        await using var verification = database.CreateContext();
        var entry = await verification.Events.SingleAsync();
        var schedule = await verification.EventSchedules.SingleAsync();
        var occurrence = await verification.EventOccurrences.SingleAsync();
        entry.Title.Should().Be("変更した予定");
        entry.Description.Should().Be("新しい説明");
        entry.DataVersion.Should().Be(2);
        entry.CreatedAt.Should().Be(original.CreatedAt);
        entry.UpdatedAt.Should().Be(Now.AddHours(1));
        entry.Priority.Should().Be(original.Priority);
        entry.Status.Should().Be("active");
        schedule.Id.Should().Be(scheduleId);
        schedule.DefinitionVersion.Should().Be(2);
        schedule.GeneratedVersion.Should().Be(2);
        schedule.GenerationStatus.Should().Be("reflected");
        schedule.GeneratedFrom.Should().Be(Now.AddHours(1));
        schedule.GeneratedUntil.Should().Be(Now.AddHours(1).AddYears(1));
        occurrence.Id.Should().Be(occurrenceId);
        occurrence.StartsAt.Should().Be(schedule.StartsAt);
        (occurrence.EndsAt - occurrence.StartsAt).Should().Be(TimeSpan.FromMinutes(1));
        occurrence.OccurrenceDate.Should().Be(new DateOnly(2026, 11, 9));
        occurrence.SourceVersion.Should().Be(2);
        occurrence.ReflectedVersion.Should().Be(2);
        occurrence.GenerationSource.Should().Be("immediate");
        occurrence.ReflectedAt.Should().Be(Now.AddHours(1));
    }

    [Fact]
    public async Task 別予定との重複は確認するまで変更しない() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var service = Service(context);
        var other = await service.RegisterAsync(new(calendar.Id, "別の予定", Start.AddHours(1), Start.AddHours(2)));
        var request = new App.Domain.Models.OneTimeEventRequest(calendar.Id, "重複する変更", Start.AddMinutes(90));

        var warned = await service.UpdateAsync(id, 1, request);

        warned.RequiresConfirmation.Should().BeTrue();
        warned.Conflicts.Should().ContainSingle(item => item.EventId == other.EventId);
        (await context.Events.AsNoTracking().SingleAsync(entry => entry.Id == id)).Title.Should().Be("変更前");
        (await context.EventSchedules.AsNoTracking().SingleAsync(item => item.EventId == id)).DefinitionVersion.Should().Be(1);
        (await context.EventOccurrences.AsNoTracking().SingleAsync(item => item.EventId == id)).SourceVersion.Should().Be(1);
        var accepted = await service.UpdateAsync(id, 1, request, confirmOverlap: true);
        accepted.EventId.Should().Be(id);
        (await context.Events.CountAsync()).Should().Be(2);
        (await context.Events.AsNoTracking().SingleAsync(entry => entry.Id == id)).DataVersion.Should().Be(2);
    }

    [Fact]
    public async Task 同じ利用者のカレンダーへ時差を考慮して移動できる() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var target = await new UserCalendarService(context).CreateAsync(calendar.UserId, "UTCの予定", "UTC");

        await Service(context).UpdateAsync(id, 1, new(target.Id, "移動", new DateTime(2026, 11, 9, 6, 0, 0)));

        await using var verification = database.CreateContext();
        (await verification.Events.SingleAsync()).UserCalendarId.Should().Be(target.Id);
        var schedule = await verification.EventSchedules.SingleAsync();
        schedule.TimeZoneId.Should().Be("UTC");
        schedule.StartsAt.Should().Be(new DateTimeOffset(2026, 11, 9, 6, 0, 0, TimeSpan.Zero));
        (await verification.EventOccurrences.SingleAsync()).OccurrenceDate.Should().Be(new DateOnly(2026, 11, 9));
    }

    [Fact]
    public async Task 別利用者のカレンダーへは移動できない() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var otherUser = await new UserService(context).CreateAsync("別の利用者");
        var target = await new UserCalendarService(context).CreateAsync(otherUser.Id, "別人の予定");

        Func<Task> update = () => Service(context).UpdateAsync(id, 1, new(target.Id, "移動", Start));

        (await update.Should().ThrowAsync<EventValidationException>()).Which.FieldName.Should().Be("UserCalendarId");
        (await context.Events.AsNoTracking().SingleAsync()).UserCalendarId.Should().Be(calendar.Id);
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(366)]
    public async Task 生成範囲の外へ変更すると古い発生データを削除し戻すと生成する(int days) {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var service = Service(context);

        await service.UpdateAsync(id, 1, new(calendar.Id, "範囲外", Start.AddDays(days)));

        (await context.EventOccurrences.CountAsync()).Should().Be(0);
        (await context.EventSchedules.AsNoTracking().SingleAsync()).GeneratedVersion.Should().Be(2);
        await service.UpdateAsync(id, 2, new(calendar.Id, "範囲内", Start));
        var occurrence = await context.EventOccurrences.AsNoTracking().SingleAsync();
        occurrence.SourceVersion.Should().Be(3);
        occurrence.ReflectedVersion.Should().Be(3);
    }

    [Fact]
    public async Task 取消は履歴と発生データを保持して重複対象から外す() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var original = await context.EventOccurrences.AsNoTracking().SingleAsync();
        var service = Service(context);

        (await service.CancelAsync(id, 1)).Should().BeTrue();
        (await service.CancelAsync(id, 1)).Should().BeFalse();

        await using var verification = database.CreateContext();
        var entry = await verification.Events.SingleAsync();
        entry.Title.Should().Be("変更前");
        entry.Status.Should().Be("cancelled");
        entry.DataVersion.Should().Be(2);
        var schedule = await verification.EventSchedules.SingleAsync();
        schedule.DefinitionVersion.Should().Be(2);
        schedule.GeneratedVersion.Should().Be(2);
        var occurrence = await verification.EventOccurrences.SingleAsync();
        occurrence.Id.Should().Be(original.Id);
        occurrence.StartsAt.Should().Be(original.StartsAt);
        occurrence.OccurrenceStatus.Should().Be("cancelled");
        occurrence.ReflectionStatus.Should().Be("reflected");
        occurrence.SourceVersion.Should().Be(2);
        (await service.GetAllAsync()).Should().ContainSingle(item => item.Event.Status == "cancelled");
        (await service.RegisterAsync(new(calendar.Id, "同じ時刻の新予定", Start))).RequiresConfirmation.Should().BeFalse();
    }

    [Fact]
    public async Task 発生データがなくカレンダーが無効でも取消できる() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context, Start.AddYears(2));
        calendar.IsActive = false;
        await context.SaveChangesAsync();

        await Service(context).CancelAsync(id, 1);

        (await context.Events.AsNoTracking().SingleAsync()).Status.Should().Be("cancelled");
        (await context.EventOccurrences.CountAsync()).Should().Be(0);
        (await context.EventSchedules.AsNoTracking().SingleAsync()).GenerationStatus.Should().Be("reflected");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 古い画面からの変更と取消は保存しない(bool cancel) {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var staleContext = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(staleContext);
        await using (var other = database.CreateContext()) {
            await Service(other).UpdateAsync(id, 1, new(calendar.Id, "別画面で変更", Start));
        }

        Func<Task> change = async () => {
            if (cancel) await Service(staleContext).CancelAsync(id, 1);
            else await Service(staleContext).UpdateAsync(id, 1, new(calendar.Id, "古い画面", Start));
        };

        await change.Should().ThrowAsync<EventConcurrencyException>();
        await using var verification = database.CreateContext();
        var saved = await verification.Events.SingleAsync();
        saved.Title.Should().Be("別画面で変更");
        saved.Status.Should().Be("active");
        saved.DataVersion.Should().Be(2);
    }

    [Fact]
    public async Task 取消済みの予定は変更して復活させない() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var service = Service(context);
        await service.CancelAsync(id, 1);

        Func<Task> update = () => service.UpdateAsync(id, 2, new(calendar.Id, "復活", Start));

        await update.Should().ThrowAsync<EventConcurrencyException>();
        (await context.Events.AsNoTracking().SingleAsync()).Status.Should().Be("cancelled");
    }

    [Theory]
    [InlineData("", 0, 1, "Title")]
    [InlineData("変更", 1, 2, "StartsAtLocal")]
    [InlineData("変更", 0, -1, "EndsAtLocal")]
    public async Task 入力不正なら元の予定を保つ(string title, int seconds, int endMinutes, string field) {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);

        Func<Task> update = () => Service(context).UpdateAsync(id, 1,
            new(calendar.Id, title, Start.AddSeconds(seconds), Start.AddMinutes(endMinutes)));

        (await update.Should().ThrowAsync<EventValidationException>()).Which.FieldName.Should().Be(field);
        (await context.Events.AsNoTracking().SingleAsync()).DataVersion.Should().Be(1);
        (await context.EventOccurrences.AsNoTracking().SingleAsync()).SourceVersion.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 発生データの反映失敗は変更や取消もロールバックする(bool cancel) {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectOccurrenceUpdate BEFORE UPDATE ON EventOccurrences
            BEGIN SELECT RAISE(ABORT, 'Rejected for integration test'); END;
            """);

        Func<Task> change = async () => {
            if (cancel) await Service(context).CancelAsync(id, 1);
            else await Service(context).UpdateAsync(id, 1, new(calendar.Id, "保存失敗", Start.AddHours(2)));
        };

        await change.Should().ThrowAsync<DbUpdateException>();
        await using var verification = database.CreateContext();
        var saved = await verification.Events.SingleAsync();
        saved.Title.Should().Be("変更前");
        saved.Status.Should().Be("active");
        saved.DataVersion.Should().Be(1);
        (await verification.EventSchedules.SingleAsync()).DefinitionVersion.Should().Be(1);
        (await verification.EventOccurrences.SingleAsync()).OccurrenceStatus.Should().Be("generated");
    }

    [Fact]
    public async Task 繰り返し予定や存在しない予定は変更と取消の対象にしない() {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var (calendar, id) = await CreateEventAsync(context);
        var schedule = await context.EventSchedules.SingleAsync();
        schedule.RecurrenceRule = new RecurrenceRule {
            Frequency = "daily", IntervalValue = 1, StartsOn = DateOnly.FromDateTime(Start), HolidayBehavior = "execute"
        };
        await context.SaveChangesAsync();
        var service = Service(context);

        foreach (var targetId in new[] { id, long.MaxValue }) {
            Func<Task> update = () => service.UpdateAsync(targetId, 1, new(calendar.Id, "変更", Start));
            Func<Task> cancel = () => service.CancelAsync(targetId, 1);
            await update.Should().ThrowAsync<EventNotFoundException>();
            await cancel.Should().ThrowAsync<EventNotFoundException>();
            (await service.FindAsync(targetId)).Should().BeNull();
        }
    }

    private static OneTimeEventService Service(AppDbContext context, DateTimeOffset? now = null) =>
        new(context, new FixedTimeProvider(now ?? Now));

    private static async Task<(UserCalendar Calendar, long Id)> CreateEventAsync(AppDbContext context, DateTime? start = null) {
        var user = await new UserService(context).CreateAsync("所有者");
        var calendar = await new UserCalendarService(context).CreateAsync(user.Id, "個人の予定");
        var result = await Service(context).RegisterAsync(new(calendar.Id, "変更前", start ?? Start));
        return (calendar, result.EventId!.Value);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
