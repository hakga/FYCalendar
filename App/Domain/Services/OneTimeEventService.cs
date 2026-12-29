using System.Data;
using App.Data;
using App.Data.Entities;
using App.Domain.Exceptions;
using App.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace App.Domain.Services;

public sealed class OneTimeEventService(AppDbContext context, TimeProvider timeProvider) {
    public async Task<OneTimeEventRegistrationResult> RegisterAsync(
        OneTimeEventRequest request, bool confirmOverlap = false, CancellationToken cancellationToken = default) {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var values = await ResolveRequestAsync(request, cancellationToken);
        var conflicts = await FindConflictsAsync(values.Calendar.UserId, values.StartsAt, values.EndsAt, values.Zone, 0, cancellationToken);
        if (conflicts.Count > 0 && !confirmOverlap) return new OneTimeEventRegistrationResult(null, conflicts);

        var now = timeProvider.GetUtcNow().ToUniversalTime();
        var entry = new Event {
            UserCalendarId = values.Calendar.Id, Title = values.Title, Description = values.Description,
            EventType = "appointment", Priority = 50, ConflictBehavior = "warning", Status = "active", DataVersion = 1
        };
        var schedule = new EventSchedule {
            Event = entry, StartsAt = values.StartsAt, EndsAt = values.EndsAt,
            TimeZoneId = values.Calendar.TimeZoneId, IsAllDay = false, DefinitionVersion = 1
        };
        entry.EventSchedule = schedule;
        ReflectSchedule(schedule, now);
        RefreshOccurrence(schedule, request.StartsAtLocal, now);
        context.Events.Add(entry);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new OneTimeEventRegistrationResult(entry.Id, conflicts);
    }

    public async Task<OneTimeEventRegistrationResult> UpdateAsync(
        long eventId, long expectedVersion, OneTimeEventRequest request, bool confirmOverlap = false,
        CancellationToken cancellationToken = default) {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var schedule = await LoadForChangeAsync(eventId, cancellationToken);
        RequireCurrentVersion(schedule.Event, expectedVersion);
        var values = await ResolveRequestAsync(request, cancellationToken);
        var ownerId = await context.UserCalendars.AsNoTracking()
            .Where(calendar => calendar.Id == schedule.Event.UserCalendarId)
            .Select(calendar => calendar.UserId).SingleAsync(cancellationToken);
        if (values.Calendar.UserId != ownerId) {
            throw new EventValidationException(nameof(request.UserCalendarId), "同じ利用者の個人カレンダーを選択してください。");
        }
        var conflicts = await FindConflictsAsync(ownerId, values.StartsAt, values.EndsAt, values.Zone, eventId, cancellationToken);
        if (conflicts.Count > 0 && !confirmOverlap) return new OneTimeEventRegistrationResult(null, conflicts);

        AttachForChange(schedule);
        var now = timeProvider.GetUtcNow().ToUniversalTime();
        schedule.Event.UserCalendarId = values.Calendar.Id;
        schedule.Event.Title = values.Title;
        schedule.Event.Description = values.Description;
        schedule.Event.DataVersion++;
        schedule.Event.UpdatedAt = now;
        schedule.StartsAt = values.StartsAt;
        schedule.EndsAt = values.EndsAt;
        schedule.TimeZoneId = values.Calendar.TimeZoneId;
        schedule.DefinitionVersion++;
        ReflectSchedule(schedule, now);
        RefreshOccurrence(schedule, request.StartsAtLocal, now);
        await SaveChangeAsync(eventId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new OneTimeEventRegistrationResult(eventId, conflicts);
    }

    public async Task<bool> CancelAsync(long eventId, long expectedVersion, CancellationToken cancellationToken = default) {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var schedule = await LoadForChangeAsync(eventId, cancellationToken);
        if (schedule.Event.Status == "cancelled") return false;
        RequireCurrentVersion(schedule.Event, expectedVersion);
        AttachForChange(schedule);
        var now = timeProvider.GetUtcNow().ToUniversalTime();
        schedule.Event.Status = "cancelled";
        schedule.Event.DataVersion++;
        schedule.Event.UpdatedAt = now;
        schedule.DefinitionVersion++;
        ReflectSchedule(schedule, now);
        foreach (var occurrence in schedule.EventOccurrences) {
            occurrence.OccurrenceStatus = "cancelled";
            ReflectOccurrence(occurrence, schedule.DefinitionVersion, now);
        }
        await SaveChangeAsync(eventId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<EventSchedule>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await PersonalSingles().Include(schedule => schedule.Event).ThenInclude(entry => entry.UserCalendar!).ThenInclude(calendar => calendar.User)
            .OrderByDescending(schedule => schedule.EventId).ToListAsync(cancellationToken);

    public Task<EventSchedule?> FindAsync(long eventId, CancellationToken cancellationToken = default) =>
        PersonalSingles().Include(schedule => schedule.Event).ThenInclude(entry => entry.UserCalendar!).ThenInclude(calendar => calendar.User)
            .SingleOrDefaultAsync(schedule => schedule.EventId == eventId, cancellationToken);

    private IQueryable<EventSchedule> PersonalSingles() => context.EventSchedules.AsNoTracking()
        .Where(schedule => schedule.RecurrenceRuleId == null && !schedule.IsAllDay && schedule.Event.UserCalendarId != null);

    private async Task<EventSchedule> LoadForChangeAsync(long eventId, CancellationToken cancellationToken) =>
        await PersonalSingles().Include(schedule => schedule.Event).Include(schedule => schedule.EventOccurrences)
            .SingleOrDefaultAsync(schedule => schedule.EventId == eventId, cancellationToken)
            ?? throw new EventNotFoundException(eventId);

    private static void RequireCurrentVersion(Event entry, long expectedVersion) {
        if (expectedVersion < 1 || entry.DataVersion != expectedVersion || entry.Status != "active") {
            throw new EventConcurrencyException();
        }
    }

    private void AttachForChange(EventSchedule schedule) {
        // 同じDbContextで登録直後に変更する場合も、DBから取得した最新の値を使う。
        DetachEvent(schedule.EventId);
        context.Attach(schedule);
    }

    private void DetachEvent(long eventId) {
        foreach (var tracked in context.ChangeTracker.Entries().Where(tracked =>
            tracked.Entity is Event entry && entry.Id == eventId ||
            tracked.Entity is EventSchedule schedule && schedule.EventId == eventId ||
            tracked.Entity is EventOccurrence occurrence && occurrence.EventId == eventId).ToList()) {
            tracked.State = EntityState.Detached;
        }
    }

    private async Task SaveChangeAsync(long eventId, CancellationToken cancellationToken) {
        try {
            await context.SaveChangesAsync(cancellationToken);
        } catch (DbUpdateConcurrencyException) {
            DetachEvent(eventId);
            throw new EventConcurrencyException();
        } catch {
            DetachEvent(eventId);
            throw;
        }
    }

    private static void ReflectSchedule(EventSchedule schedule, DateTimeOffset now) {
        var from = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
        schedule.GenerationStatus = "reflected";
        schedule.GeneratedVersion = schedule.DefinitionVersion;
        schedule.GeneratedFrom = from;
        schedule.GeneratedUntil = from.AddYears(1);
        schedule.GeneratedAt = now;
        schedule.LastGenerationError = null;
        schedule.UpdatedAt = now;
    }

    private void RefreshOccurrence(EventSchedule schedule, DateTime startsAtLocal, DateTimeOffset now) {
        var current = schedule.EventOccurrences.SingleOrDefault(item => item.OccurrenceKey == "single");
        var inRange = schedule.StartsAt < schedule.GeneratedUntil && schedule.EndsAt > schedule.GeneratedFrom;
        foreach (var old in schedule.EventOccurrences.Where(item => !inRange || item != current).ToList()) {
            context.EventOccurrences.Remove(old);
            schedule.EventOccurrences.Remove(old);
        }
        if (!inRange) return;
        if (current is null) {
            current = new EventOccurrence { Event = schedule.Event, EventSchedule = schedule, OccurrenceKey = "single" };
            schedule.EventOccurrences.Add(current);
        }
        current.StartsAt = schedule.StartsAt;
        current.EndsAt = schedule.EndsAt;
        current.OccurrenceDate = DateOnly.FromDateTime(startsAtLocal);
        current.OccurrenceStatus = "generated";
        ReflectOccurrence(current, schedule.DefinitionVersion, now);
    }

    private static void ReflectOccurrence(EventOccurrence occurrence, long version, DateTimeOffset now) {
        occurrence.GenerationSource = "immediate";
        occurrence.ReflectionStatus = "reflected";
        occurrence.ReflectedAt = now;
        occurrence.SourceVersion = version;
        occurrence.ReflectedVersion = version;
        occurrence.LastErrorCode = null;
        occurrence.LastErrorMessage = null;
        occurrence.UpdatedAt = now;
    }

    private sealed record ResolvedEvent(UserCalendar Calendar, string Title, string? Description,
        TimeZoneInfo Zone, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

    private async Task<ResolvedEvent> ResolveRequestAsync(OneTimeEventRequest request, CancellationToken cancellationToken) {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 300) {
            throw new EventValidationException(nameof(request.Title), "件名を入力し、300文字以内で指定してください。");
        }

        var calendar = await context.UserCalendars.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == request.UserCalendarId, cancellationToken);
        if (calendar is null || !calendar.IsActive || calendar.CalendarType != "schedule") {
            throw new EventValidationException(nameof(request.UserCalendarId), "有効な予定用の個人カレンダーを選択してください。");
        }

        TimeZoneInfo zone;
        try {
            zone = TimeZoneInfo.FindSystemTimeZoneById(calendar.TimeZoneId);
        } catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) {
            throw new EventValidationException(nameof(request.UserCalendarId), "カレンダーのタイムゾーンを確認してください。");
        }

        var startsAt = ResolveLocalTime(request.StartsAtLocal, zone, nameof(request.StartsAtLocal));
        DateTimeOffset endsAt;
        if (request.EndsAtLocal is { } localEnd) {
            endsAt = ResolveLocalTime(localEnd, zone, nameof(request.EndsAtLocal));
        } else {
            try {
                endsAt = startsAt.AddMinutes(1);
            } catch (ArgumentOutOfRangeException) {
                throw new EventValidationException(nameof(request.EndsAtLocal), "終了日時を表現できる開始日時を指定してください。");
            }
        }
        if (endsAt <= startsAt) {
            throw new EventValidationException(nameof(request.EndsAtLocal), "終了日時は開始日時より後にしてください。");
        }

        return new ResolvedEvent(calendar, title,
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(), zone, startsAt, endsAt);
    }

    private async Task<IReadOnlyList<EventConflict>> FindConflictsAsync(
        long userId, DateTimeOffset startsAt, DateTimeOffset endsAt, TimeZoneInfo zone, long excludedEventId, CancellationToken cancellationToken) {
        // 一回限りの予定は定義から調べ、1年の生成範囲外でも重複を検出する。
        var singles = await context.EventSchedules.AsNoTracking().Where(schedule =>
                schedule.RecurrenceRuleId == null && schedule.EventId != excludedEventId && schedule.Event.Status == "active" &&
                schedule.Event.UserCalendar != null && schedule.Event.UserCalendar.UserId == userId &&
                schedule.Event.UserCalendar.IsActive && schedule.StartsAt < endsAt && schedule.EndsAt > startsAt)
            .Select(schedule => new EventConflict(schedule.EventId, schedule.Event.Title, schedule.Event.UserCalendar!.Name,
                schedule.StartsAt, schedule.EndsAt, schedule.Event.Priority)).ToListAsync(cancellationToken);
        var recurring = await context.EventOccurrences.AsNoTracking().Where(occurrence =>
                occurrence.EventSchedule.RecurrenceRuleId != null && occurrence.EventId != excludedEventId && occurrence.Event.Status == "active" &&
                occurrence.OccurrenceStatus == "generated" && occurrence.ReflectionStatus == "reflected" &&
                occurrence.Event.UserCalendar != null && occurrence.Event.UserCalendar.UserId == userId &&
                occurrence.Event.UserCalendar.IsActive && occurrence.StartsAt < endsAt && occurrence.EndsAt > startsAt)
            .Select(occurrence => new EventConflict(occurrence.EventId, occurrence.Event.Title, occurrence.Event.UserCalendar!.Name,
                occurrence.StartsAt, occurrence.EndsAt, occurrence.Event.Priority)).ToListAsync(cancellationToken);

        return singles.Concat(recurring).OrderBy(item => item.StartsAt).ThenBy(item => item.EventId)
            .Select(item => item with {
                StartsAt = TimeZoneInfo.ConvertTime(item.StartsAt, zone),
                EndsAt = TimeZoneInfo.ConvertTime(item.EndsAt, zone)
            }).ToList();
    }

    private static DateTimeOffset ResolveLocalTime(DateTime local, TimeZoneInfo zone, string field) {
        if (local.Ticks % TimeSpan.TicksPerMinute != 0) {
            throw new EventValidationException(field, "日時は秒を含めず、分単位で入力してください。");
        }
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) {
            throw new EventValidationException(field, "夏時間への切り替えで存在しない時刻です。別の時刻を指定してください。");
        }
        if (zone.IsAmbiguousTime(local)) {
            throw new EventValidationException(field, "夏時間の切り替えで二通りに解釈される時刻です。別の時刻を指定してください。");
        }
        try {
            var utc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
            if (TimeZoneInfo.ConvertTimeFromUtc(utc, zone) != local) {
                throw new EventValidationException(field, "このタイムゾーンで扱える日時を指定してください。");
            }
            return new DateTimeOffset(utc, TimeSpan.Zero);
        } catch (ArgumentException) {
            throw new EventValidationException(field, "このタイムゾーンで扱える日時を指定してください。");
        }
    }
}
