using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace App.Models.Calendars;

public sealed class EditEventViewModel : EventInputViewModel {
    [Range(1, long.MaxValue, ErrorMessage = "画面を開き直して最新の内容を確認してください。")]
    public long DataVersion { get; set; }

    [BindNever, ValidateNever]
    public long Id { get; set; }

    [BindNever, ValidateNever]
    public bool HasConcurrencyConflict { get; set; }
}
