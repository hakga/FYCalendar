using App.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace App.E2ETests;

[Collection("Browser")]
[Trait("Category", "E2E")]
public sealed class EventChangePageTests(BrowserFixture fixture) : IAsyncLifetime {
    private static DateTime Start => DateTime.UtcNow.Date.AddDays(1).AddHours(15);

    public Task InitializeAsync() => ClearDataAsync();
    public Task DisposeAsync() => ClearDataAsync();

    [Fact]
    public async Task 一覧から予定を変更して同じ利用者のカレンダーへ移動できる() {
        var start = Start;
        var (calendarId, id) = await SeedAsync(start);
        await using var database = fixture.CreateDbContext();
        var ownerId = (await database.UserCalendars.AsNoTracking().SingleAsync()).UserId;
        var target = await new UserCalendarService(database).CreateAsync(ownerId, "UTCの予定", "UTC");
        await using var context = await BrowserContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/Calendars/Events");
        await page.GetByRole(AriaRole.Link, new() { Name = "変更", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "予定変更", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("件名", new() { Exact = true })).ToHaveValueAsync("変更前");
        await Expect(page.GetByLabel("個人カレンダー", new() { Exact = true })).ToHaveValueAsync(calendarId.ToString());
        await Expect(page.GetByLabel("開始日時", new() { Exact = true })).ToHaveValueAsync(start.ToString("yyyy-MM-ddTHH:mm"));
        await page.GetByLabel("個人カレンダー", new() { Exact = true }).SelectOptionAsync(target.Id.ToString());
        var newLocal = start.AddHours(2);
        await FillChangeAsync(page, "  変更した面談  ", newLocal);
        await page.GetByLabel("説明", new() { Exact = true }).FillAsync("  変更した説明  ");

        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("「変更した面談」を変更しました。");
        await Expect(page.Locator("tbody tr")).ToContainTextAsync("UTCの予定");
        await page.ReloadAsync();
        Assert.Equal(1, await database.Events.CountAsync());
        var entry = await database.Events.AsNoTracking().SingleAsync();
        Assert.Equal(id, entry.Id);
        Assert.Equal(target.Id, entry.UserCalendarId);
        Assert.Equal("変更した説明", entry.Description);
        Assert.Equal(2, entry.DataVersion);
        var schedule = await database.EventSchedules.AsNoTracking().SingleAsync();
        var occurrence = await database.EventOccurrences.AsNoTracking().SingleAsync();
        Assert.Equal(new DateTimeOffset(newLocal, TimeSpan.Zero), schedule.StartsAt);
        Assert.Equal(TimeSpan.FromMinutes(1), schedule.EndsAt - schedule.StartsAt);
        Assert.Equal(schedule.StartsAt, occurrence.StartsAt);
        Assert.Equal(2, occurrence.ReflectedVersion);
    }

    [Fact]
    public async Task 同じ日時のまま変更しても自分自身を重複扱いしない() {
        var (_, id) = await SeedAsync(Start);
        await using var context = await BrowserContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/Calendars/EditEvent/{id}");

        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        await using var database = fixture.CreateDbContext();
        Assert.Equal(1, await database.Events.CountAsync());
        Assert.Equal(2, (await database.Events.SingleAsync()).DataVersion);
    }

    [Fact]
    public async Task 重複する変更は確認後に保存し入力変更時は再確認する() {
        var start = Start;
        var (calendarId, id) = await SeedAsync(start);
        await using var database = fixture.CreateDbContext();
        await new OneTimeEventService(database, TimeProvider.System)
            .RegisterAsync(new(calendarId, "別の面談", start.AddHours(1), start.AddHours(2)));
        await using var context = await BrowserContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/Calendars/EditEvent/{id}");
        await FillChangeAsync(page, "重複する変更", start.AddMinutes(90));

        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(page.Locator("[data-conflict-warning]")).ToContainTextAsync("別の面談");
        Assert.Equal(1, (await database.Events.AsNoTracking().SingleAsync(entry => entry.Id == id)).DataVersion);
        await page.GetByLabel("重複を確認して登録する", new() { Exact = true }).CheckAsync();
        await page.GetByLabel("件名", new() { Exact = true }).FillAsync("確認し直した変更");
        await Expect(page.GetByLabel("重複を確認して登録する", new() { Exact = true })).Not.ToBeCheckedAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();
        await Expect(page.Locator("[data-conflict-warning]")).ToBeVisibleAsync();
        await page.GetByLabel("重複を確認して登録する", new() { Exact = true }).CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        Assert.Equal(2, await database.Events.CountAsync());
        Assert.Equal("確認し直した変更", (await database.Events.AsNoTracking().SingleAsync(entry => entry.Id == id)).Title);
    }

    [Fact]
    public async Task 取消は確認後に履歴を残して同時刻の新規登録を許可する() {
        var start = Start;
        var (calendarId, id) = await SeedAsync(start);
        await using var context = await BrowserContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/Calendars/Events");
        await page.GetByRole(AriaRole.Link, new() { Name = "取消", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "予定取消", Exact = true })).ToBeVisibleAsync();
        await using var database = fixture.CreateDbContext();
        Assert.Equal("active", (await database.Events.AsNoTracking().SingleAsync()).Status);

        await page.GetByRole(AriaRole.Button, new() { Name = "予定を取り消す", Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        await Expect(page.Locator("tbody tr")).ToContainTextAsync("取消済み");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "変更", Exact = true })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "取消", Exact = true })).ToHaveCountAsync(0);
        Assert.Equal(1, await database.Events.CountAsync());
        Assert.Equal("cancelled", (await database.EventOccurrences.AsNoTracking().SingleAsync()).OccurrenceStatus);
        await page.GotoAsync($"/Calendars/CancelEvent/{id}");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "予定を取り消す", Exact = true })).ToBeDisabledAsync();
        await page.GotoAsync($"/Calendars/EditEvent/{id}");
        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        await page.GotoAsync($"/Calendars/CreateEvent?userCalendarId={calendarId}");
        await page.GetByLabel("件名", new() { Exact = true }).FillAsync("同時刻の新予定");
        await page.GetByLabel("開始日時", new() { Exact = true }).FillAsync(start.ToString("yyyy-MM-ddTHH:mm"));
        await page.GetByRole(AriaRole.Button, new() { Name = "登録する", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        Assert.Equal(2, await database.Events.CountAsync());
    }

    [Fact]
    public async Task 別画面で変更されたら入力を保って開き直しを案内する() {
        var (_, id) = await SeedAsync(Start);
        await using var context = await BrowserContextAsync();
        var first = await context.NewPageAsync();
        var second = await context.NewPageAsync();
        await first.GotoAsync($"/Calendars/EditEvent/{id}");
        await second.GotoAsync($"/Calendars/EditEvent/{id}");
        await first.GetByLabel("件名", new() { Exact = true }).FillAsync("別画面の変更");
        await first.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();
        await Expect(first).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        await second.GetByLabel("件名", new() { Exact = true }).FillAsync("入力中の件名");

        await second.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(second.GetByText("この予定は別の画面で変更または取消されています。画面を開き直して最新の内容を確認してください。", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(second.GetByLabel("件名", new() { Exact = true })).ToHaveValueAsync("入力中の件名");
        await Expect(second.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true })).ToBeDisabledAsync();
        await second.GetByRole(AriaRole.Link, new() { Name = "最新の内容を開き直す", Exact = true }).ClickAsync();
        await Expect(second.GetByLabel("件名", new() { Exact = true })).ToHaveValueAsync("別画面の変更");
        await using var database = fixture.CreateDbContext();
        Assert.Equal(2, (await database.Events.AsNoTracking().SingleAsync()).DataVersion);
    }

    [Fact]
    public async Task 取消確認中の変更は最新内容を確認するまで取り消さない() {
        var (calendarId, id) = await SeedAsync(Start);
        await using var context = await BrowserContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/Calendars/CancelEvent/{id}");
        await using var database = fixture.CreateDbContext();
        await new OneTimeEventService(database, TimeProvider.System).UpdateAsync(id, 1, new(calendarId, "更新された予定", Start));

        await page.GetByRole(AriaRole.Button, new() { Name = "予定を取り消す", Exact = true }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "予定を取り消す", Exact = true })).ToBeDisabledAsync();
        Assert.Equal("active", (await database.Events.AsNoTracking().SingleAsync()).Status);
        await page.GetByRole(AriaRole.Link, new() { Name = "最新の内容を開き直す", Exact = true }).ClickAsync();
        await Expect(page.GetByText("更新された予定", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "予定を取り消す", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/Calendars/Events");
        Assert.Equal("cancelled", (await database.Events.AsNoTracking().SingleAsync()).Status);
    }

    [Theory]
    [InlineData("Title", "件名を入力してください。")]
    [InlineData("EndsAtLocal", "終了日時は開始日時より後にしてください。")]
    [InlineData("DataVersion", "画面を開き直して最新の内容を確認してください。")]
    public async Task JavaScriptが無効でも不正な変更を保存しない(string field, string error) {
        var start = Start;
        var (_, id) = await SeedAsync(start);
        await using var context = await BrowserContextAsync(javaScriptEnabled: false);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/Calendars/EditEvent/{id}");
        if (field == "Title") await page.GetByLabel("件名", new() { Exact = true }).FillAsync("  ");
        if (field == "EndsAtLocal") await page.GetByLabel("終了日時", new() { Exact = true }).FillAsync(start.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm"));
        if (field == "DataVersion") await page.Locator("#DataVersion").EvaluateAsync("input => input.remove()");
        await page.Locator("form").EvaluateAsync("form => form.noValidate = true");

        await page.GetByRole(AriaRole.Button, new() { Name = "変更する", Exact = true }).ClickAsync();

        await Expect(page.Locator($"[data-valmsg-for='{field}']")).ToHaveTextAsync(error);
        await using var database = fixture.CreateDbContext();
        var saved = await database.Events.AsNoTracking().SingleAsync();
        Assert.Equal("変更前", saved.Title);
        Assert.Equal(1, saved.DataVersion);
    }

    [Theory]
    [InlineData("/Calendars/EditEvent/1")]
    [InlineData("/Calendars/CancelEvent/1")]
    public async Task 偽造防止トークンのない変更と取消は拒否される(string path) {
        await using var context = await BrowserContextAsync();

        Assert.Equal(400, (await context.APIRequest.PostAsync(path)).Status);
    }

    [Theory]
    [InlineData("EditEvent")]
    [InlineData("CancelEvent")]
    public async Task 存在しない予定の画面は404を返す(string action) {
        await using var context = await BrowserContextAsync();

        Assert.Equal(404, (await context.APIRequest.GetAsync($"/Calendars/{action}/{long.MaxValue}")).Status);
    }

    private Task<IBrowserContext> BrowserContextAsync(bool javaScriptEnabled = true) =>
        fixture.Browser.NewContextAsync(new() { BaseURL = fixture.BaseUrl, JavaScriptEnabled = javaScriptEnabled });

    private static async Task FillChangeAsync(IPage page, string title, DateTime start) {
        await page.GetByLabel("件名", new() { Exact = true }).FillAsync(title);
        await page.GetByLabel("開始日時", new() { Exact = true }).FillAsync(start.ToString("yyyy-MM-ddTHH:mm"));
        await page.GetByLabel("終了日時", new() { Exact = true }).FillAsync("");
    }

    private async Task<(long CalendarId, long EventId)> SeedAsync(DateTime start) {
        await using var database = fixture.CreateDbContext();
        var user = await new UserService(database).CreateAsync("所有者");
        var calendar = await new UserCalendarService(database).CreateAsync(user.Id, "個人の予定");
        var result = await new OneTimeEventService(database, TimeProvider.System).RegisterAsync(new(calendar.Id, "変更前", start));
        return (calendar.Id, result.EventId!.Value);
    }

    private async Task ClearDataAsync() {
        await using var database = fixture.CreateDbContext();
        await database.EventOccurrences.ExecuteDeleteAsync();
        await database.EventSchedules.ExecuteDeleteAsync();
        await database.Events.ExecuteDeleteAsync();
        await database.UserCalendars.ExecuteDeleteAsync();
        await database.Users.ExecuteDeleteAsync();
    }
}
