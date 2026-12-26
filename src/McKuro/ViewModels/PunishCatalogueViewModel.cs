using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Wiki;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>战双公开角色图鉴。只缓存公开条目；切换账号不影响搜索或选择。</summary>
public sealed partial class PunishCatalogueViewModel(WikiClient wiki) : ViewModelBase
{
    private readonly string _all = LanguageService.Get("Roles.AllAttr");
    private IReadOnlyList<PunishCatalogueEntry> _catalogue = [];
    private CancellationTokenSource? _load;
    private bool _active;
    private bool _loadFailed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _isBusy;

    [ObservableProperty] private string? _searchText;
    [ObservableProperty] private string? _selectedAttribute = LanguageService.Get("Roles.AllAttr");
    [ObservableProperty] private PunishCatalogueEntry? _selectedEntry;
    [ObservableProperty] private bool _openFailed;

    public IReadOnlyList<PunishCatalogueEntry> Entries { get; private set; } = [];
    public IReadOnlyList<string> AttributeOptions { get; private set; } = [LanguageService.Get("Roles.AllAttr")];
    public bool HasEntries => Entries.Count > 0;
    public bool HasSelection => SelectedEntry is not null;

    public string StatusText => IsBusy ? LanguageService.Get("Punish.Catalogue.Loading")
        : _loadFailed ? LanguageService.Get(_catalogue.Count == 0 ? "Punish.Catalogue.Failed" : "Punish.Catalogue.Stale")
        : _catalogue.Count == 0 ? LanguageService.Get("Punish.Catalogue.Empty")
        : !HasEntries ? LanguageService.Get("Punish.Catalogue.NoMatch")
        : LanguageService.Format("Punish.Catalogue.Count", Entries.Count, _catalogue.Count);

    public override void SetPageActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        RefreshCommand.NotifyCanExecuteChanged();
        if (!active)
        {
            var previous = _load;
            _load = null;
            previous?.Cancel();
            IsBusy = false;
            OpenFailed = false;
        }
        else if (_catalogue.Count == 0)
        {
            _ = RefreshCommand.ExecuteAsync(null);
        }
    }

    private bool CanRefresh() => _active && !IsBusy;

    // 重新激活时上一轮可能仍在取消；允许新请求立即启动，只有当前轮能更新页面。
    [RelayCommand(CanExecute = nameof(CanRefresh), AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        if (!CanRefresh()) return;
        using var source = new CancellationTokenSource();
        _load = source;
        IsBusy = true;
        try
        {
            var result = await wiki.GetPunishCatalogueAsync(source.Token);
            if (_load != source) return;
            _loadFailed = result is null;
            if (result is null) return;

            var attribute = SelectedAttribute;
            var entryId = SelectedEntry?.EntryId;
            _catalogue = result;
            AttributeOptions = [_all, .. result.SelectMany(x => x.Attributes).Distinct(StringComparer.Ordinal)];
            OnPropertyChanged(nameof(AttributeOptions));
            SelectedAttribute = attribute is not null && AttributeOptions.Contains(attribute) ? attribute : _all;
            ApplyFilter(entryId);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        finally
        {
            if (_load == source)
            {
                _load = null;
                IsBusy = false;
            }
        }
    }

    partial void OnSearchTextChanged(string? value) => ApplyFilter(SelectedEntry?.EntryId);
    partial void OnSelectedAttributeChanged(string? value) => ApplyFilter(SelectedEntry?.EntryId);

    partial void OnSelectedEntryChanged(PunishCatalogueEntry? value)
    {
        OpenFailed = false;
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void ResetFilters()
    {
        SearchText = "";
        SelectedAttribute = _all;
    }

    private void ApplyFilter(long? previousId)
    {
        var search = SearchText?.Trim() ?? "";
        var attribute = SelectedAttribute;
        Entries = _catalogue.Where(x => x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            && (attribute is null || attribute == _all || x.Attributes.Contains(attribute))).ToArray();
        OnPropertyChanged(nameof(Entries));
        SelectedEntry = Entries.FirstOrDefault(x => x.EntryId == previousId) ?? (HasEntries ? Entries[0] : null);
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(StatusText));
    }

    internal async Task OpenDetailAsync(Func<Uri, Task<bool>> launch)
    {
        if (!_active || SelectedEntry is not { EntryId: > 0 } entry) return;
        bool success;
        try
        {
            success = await launch(new Uri(entry.DetailUrl));
        }
        catch (Exception)
        {
            success = false;
        }
        if (_active && ReferenceEquals(entry, SelectedEntry)) OpenFailed = !success;
    }
}
