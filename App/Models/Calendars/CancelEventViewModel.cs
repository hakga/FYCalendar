using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace App.Models.Calendars;

public sealed class CancelEventViewModel {
    [Range(1, long.MaxValue, ErrorMessage = "画面を開き直して最新の内容を確認してください。")]
    public long DataVersion { get; set; }

    [BindNever, ValidateNever]
    public long Id { get; set; }

    [BindNever, ValidateNever]
    public string Title { get; set; } = string.Empty;

    [BindNever, ValidateNever]
    public string UserName { get; set; } = string.Empty;

    [BindNever, ValidateNever]
    public string CalendarName { get; set; } = string.Empty;

    [BindNever, ValidateNever]
    public DateTimeOffset StartsAt { get; set; }

    [BindNever, ValidateNever]
    public DateTimeOffset EndsAt { get; set; }

    [BindNever, ValidateNever]
    public string TimeZoneId { get; set; } = string.Empty;

    [BindNever, ValidateNever]
    public bool IsCancelled { get; set; }

    [BindNever, ValidateNever]
    public bool HasConcurrencyConflict { get; set; }
}
