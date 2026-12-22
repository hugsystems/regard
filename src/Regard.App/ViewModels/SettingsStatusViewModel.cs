using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>Signals that the status list changed (the contact page reloads its filter chips and status combo when it is shown next).</summary>
public static class StatusChanges
{
    private static int _version;

    public static int Version => Volatile.Read(ref _version);

    public static void Raise() => Interlocked.Increment(ref _version);
}

/// <summary>Colors for statuses: a safe preset palette and the contrast warning shown next to the color picker.</summary>
public static class StatusColors
{
    /// <summary>Colors that keep black or white badge text at 4.5:1 or better.</summary>
    public static readonly string[] Presets =
        ["#1F6FD1", "#2E7D32", "#C25400", "#B3261E", "#6A1B9A", "#00838F", "#546E7A", "#F9A825", "#8D6E63", "#7CB342"];

    /// <summary>Empty when the badge text is readable, else the German hint with the measured ratio.</summary>
    public static string Warning(string? hex) =>
        ContrastMath.IsReadable(hex) ? "" : L10n.Format("Status.ContrastWarning", ContrastMath.BestRatio(hex).ToString("0.0", L10n.Culture));
}

/// <summary>One status of the settings list: label and color are editable, the code is fixed, delete is only offered when no contact uses it.</summary>
public sealed partial class StatusEditRow : ObservableObject
{
    private string _savedLabel;
    private readonly string _storedLabel;   // what the database holds; the box shows the translated name of a built-in status
    private string _savedColor;

    public StatusEditRow(StatusUsage usage)
    {
        Code = usage.Status.Code;
        Sort = usage.Status.Sort;
        ContactCount = usage.ContactCount;
        _label = _savedLabel = usage.Status.DisplayLabel;
        _storedLabel = usage.Status.Label;
        _color = _savedColor = usage.Status.Color;
    }

    public string Code { get; }
    public int Sort { get; }
    public int ContactCount { get; }
    public bool CanDelete => ContactCount == 0;

    [ObservableProperty] private string _label;
    [ObservableProperty] private string _color;

    public string UsageText => ContactCount == 0 ? L10n.Get("Status.Unused") : L10n.Format("Status.Used", ContactCount);
    public string DeleteTip => CanDelete ? L10n.Get("Status.DeleteTip") : L10n.Get("Status.DeleteBlocked");

    public bool IsDirty => Label != _savedLabel || !string.Equals(Color, _savedColor, StringComparison.OrdinalIgnoreCase);

    /// <summary>Warning when neither black nor white text reaches 4.5:1 on this color; empty when fine.</summary>
    public string ContrastWarning => StatusColors.Warning(Color);

    partial void OnLabelChanged(string value) => OnPropertyChanged(nameof(IsDirty));

    partial void OnColorChanged(string value)
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ContrastWarning));
        OnPropertyChanged(nameof(HasContrastWarning));
    }

    public bool HasContrastWarning => ContrastWarning.Length > 0;

    internal void MarkSaved()
    {
        _savedLabel = Label;
        _savedColor = Color;
        OnPropertyChanged(nameof(IsDirty));
    }

    /// <summary>An untouched label keeps the stored text (a built-in status stays translatable); a typed one is stored as typed.</summary>
    internal Status ToStatus() => new() { Code = Code, Label = Label == _savedLabel ? _storedLabel : Label.Trim(), Color = Color, Sort = Sort };
}

/// <summary>
/// "Status verwalten" on the settings page: list with usage count, add, change label or color, delete when unused.
/// All rules (code format, label, color) are checked by <see cref="StatusService"/>; this class only shows its messages.
/// </summary>
public sealed partial class SettingsStatusViewModel : ObservableObject
{
    public const string DefaultColor = "#546E7A";

    private readonly StatusService _statuses;

    public SettingsStatusViewModel(StatusService statuses) => _statuses = statuses;

    public ObservableCollection<StatusEditRow> Items { get; } = new();

    [ObservableProperty] private string _newCode = "";
    [ObservableProperty] private string _newLabel = "";
    [ObservableProperty] private string _newColor = DefaultColor;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageIsError;

    public bool HasMessage => Message is not null;
    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(HasMessage));

    public string NewColorWarning => StatusColors.Warning(NewColor);
    public bool HasNewColorWarning => NewColorWarning.Length > 0;

    partial void OnNewColorChanged(string value)
    {
        OnPropertyChanged(nameof(NewColorWarning));
        OnPropertyChanged(nameof(HasNewColorWarning));
    }

    public async Task LoadAsync()
    {
        var list = await _statuses.ListWithUsageAsync();
        Items.Clear();
        foreach (var usage in list) Items.Add(new StatusEditRow(usage));
    }

    public async Task<bool> AddAsync()
    {
        var code = NewCode.Trim().ToUpperInvariant();
        if (Items.Any(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase)))
            return Fail(L10n.Format("Status.Exists", code));
        var next = Items.Count == 0 ? 1 : Items.Max(i => i.Sort) + 1;
        var label = NewLabel.Trim();
        return await RunAsync(async () =>
        {
            await _statuses.SaveAsync(new Status { Code = code, Label = label, Color = NewColor.Trim(), Sort = next });
            NewCode = "";
            NewLabel = "";
            NewColor = DefaultColor;
            return L10n.Format("Status.Added", label);
        });
    }

    public Task<bool> SaveAsync(StatusEditRow row) => RunAsync(async () =>
    {
        await _statuses.SaveAsync(row.ToStatus());
        row.MarkSaved();
        return L10n.Format("Status.Saved", row.Label.Trim());
    });

    public Task<bool> DeleteAsync(StatusEditRow row) => RunAsync(async () =>
    {
        await _statuses.DeleteAsync(row.Code);
        return L10n.Format("Status.Deleted", row.Label);
    });

    private async Task<bool> RunAsync(Func<Task<string>> action)
    {
        try
        {
            var text = await action();
            StatusChanges.Raise();
            await LoadAsync();
            Message = text;
            MessageIsError = false;
            return true;
        }
        catch (RegardValidationException ex)
        {
            return Fail(Regard.Core.UserMessages.Describe(ex));
        }
        catch (InvalidOperationException)
        {
            // StatusService.DeleteAsync: a contact (also one in the recycle bin) still uses the status.
            await LoadAsync();
            return Fail(L10n.Get("Status.DeleteBlocked"));
        }
    }

    private bool Fail(string text)
    {
        Message = text;
        MessageIsError = true;
        return false;
    }
}
