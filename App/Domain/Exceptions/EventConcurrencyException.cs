namespace App.Domain.Exceptions;

public sealed class EventConcurrencyException()
    : Exception("この予定は別の画面で変更または取消されています。画面を開き直して最新の内容を確認してください。") { }
