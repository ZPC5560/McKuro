using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Wiki;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>战双指挥官信息仅在本页内存中保留。公开图鉴不依赖登录，也不是个人拥有列表。</summary>
public sealed partial class PunishRolesViewModel(
    IKuroClient client, Func<KuroAccount?> currentAccount, WikiClient wiki, IMessenger messenger,
    PunishCommanderService commanders) : ViewModelBase
{
    public PunishCatalogueViewModel Catalogue { get; } = new(wiki);
    private bool _active;
    private CancellationTokenSource? _request;
    private KuroAccount? _owner;

    [ObservableProperty] private int _tabIndex;
    [ObservableProperty] private bool _loggedIn;
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _statusText = "";
    public bool HasStatus => LoggedIn && StatusText.Length != 0;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSwitchCommander))]
    private IReadOnlyList<CommanderOption> _commanders = [];
    public bool CanSwitchCommander => Commanders.Count > 1;
    [ObservableProperty] private IReadOnlyList<CommanderMetric> _progress = [];

    private CommanderOption? _selected;
    public CommanderOption? Selected
    {
        get => _selected;
        set
        {
            if (!_active || value is null || ReferenceEquals(value, _selected) || !Commanders.Contains(value)) return;
            if (!ReferenceEquals(_owner, currentAccount()))
            {
                ResetAccount();
                return;
            }
            CurrentLoad = LoadAsync(value);
        }
    }

    public bool HasSelection => Selected is not null;
    internal Task CurrentLoad { get; private set; } = Task.CompletedTask;

    internal const int CatalogueTab = 4;

    partial void OnTabIndexChanged(int value)
    {
        ClearCollection();
        Catalogue.SetPageActive(_active && value == CatalogueTab);
        if (!_active || !LoggedIn || value == CatalogueTab) return;
        if (!HasSelection && !IsBusy) CurrentLoad = LoadAsync(null);
        else if (HasSelection && value != 0) CollectionLoad = LoadCollectionAsync();
    }

    public override void SetPageActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        ResetAccount();
        if (LoggedIn && TabIndex != CatalogueTab) CurrentLoad = LoadAsync(null);
        Catalogue.SetPageActive(active && TabIndex == CatalogueTab);
    }

    internal void ResetAccount()
    {
        CancelRequest();
        ClearCommanders();
        var account = _active ? currentAccount() : null;
        LoggedIn = account != null && !string.IsNullOrWhiteSpace(account.UserId) && !string.IsNullOrWhiteSpace(account.Token);
        AccountName = LoggedIn ? (string.IsNullOrWhiteSpace(account!.Nickname) ? account.UserId : account.Nickname) : "";
        StatusText = LoggedIn ? "" : LanguageService.Get("Roles.NotLoggedIn");
    }

    private void CancelRequest()
    {
        var previous = _request;
        _request = null;
        previous?.Cancel();
        IsBusy = false;
    }

    private void ClearCommanders()
    {
        ClearCollection();
        _owner = null;
        SetSelection(null);
        Commanders = [];
        Progress = [];
    }

    private void SetSelection(CommanderOption? value)
    {
        if (SetProperty(ref _selected, value, nameof(Selected))) OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void OpenAccount() => messenger.Send(new NavigationRequestedMessage(NavigationKeys.Account));

    [RelayCommand]
    private void Sync()
    {
        if (_active && LoggedIn && !IsBusy && TabIndex == 0) CurrentLoad = LoadAsync(null, forceRefresh: true);
    }

    // 一次同步只查一名指挥官。切服允许打断上一个查询，延迟返回的旧请求不能改动选择、文案或忙碌态。
    private async Task LoadAsync(CommanderOption? selection, bool forceRefresh = false)
    {
        var account = currentAccount();
        if (account is null || string.IsNullOrWhiteSpace(account.UserId) || string.IsNullOrWhiteSpace(account.Token))
        {
            ResetAccount();
            return;
        }
        var userId = account.UserId;
        CancelRequest();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _request = request;
        bool IsCurrent() => ReferenceEquals(request, _request) && ReferenceEquals(currentAccount(), account)
            && account.UserId == userId;

        var selectionChanged = selection is not null;
        if (selectionChanged) ClearCollection();
        if (selection is null) ClearCommanders();
        Progress = [];
        IsBusy = true;
        StatusText = LanguageService.Get("Punish.Loading");
        try
        {
            if (selection is null)
            {
                var roles = await commanders.GetCommandersAsync(account, forceRefresh, request.Token);
                if (!IsCurrent()) return;
                request.Token.ThrowIfCancellationRequested();
                if (roles is not { Count: > 0 })
                {
                    StatusText = LanguageService.Get(roles is null ? "Punish.Failed" : "Punish.Empty");
                    return;
                }
                _owner = account;
                Commanders = roles.Select(role => new CommanderOption(role)).ToArray();
                var selectedRole = commanders.SelectedFrom(roles);
                selection = Commanders.Single(c => ReferenceEquals(c.Role, selectedRole));
            }
            SetSelection(selection);
            if (selectionChanged) commanders.Select(selection.Role);
            if (TabIndex is > 0 and < CatalogueTab) CollectionLoad = LoadCollectionAsync();
            var daily = await client.GetPunishDailyAsync(account, selection.Role, request.Token);
            if (!IsCurrent()) return;
            request.Token.ThrowIfCancellationRequested();
            Progress = ToMetrics(daily);
            StatusText = Progress.Count == 0 ? LanguageService.Get("Punish.DailyFailed") : "";
        }
        catch (Exception)
        {
            if (IsCurrent()) StatusText = LanguageService.Get(HasSelection ? "Punish.DailyFailed" : "Punish.Failed");
        }
        finally
        {
            if (ReferenceEquals(request, _request))
            {
                if (!IsCurrent()) ResetAccount();
                _request = null;
                IsBusy = false;
            }
        }
    }

    private static List<CommanderMetric> ToMetrics(PunishDailyData? data)
    {
        var rows = new List<CommanderMetric>();
        void Add(string key, PunishProgress? item, string icon)
        {
            if (item?.Display is { } value) rows.Add(new(LanguageService.Get(key), value, icon, item));
        }
        Add("Punish.Serum", data?.Serum, "actionIcon.png");
        Add("Punish.Dorm", data?.Dorm, "dormIcon.png");
        Add("Punish.Active", data?.Activity, "activeIcon.png");
        if (data?.HasSignIn is { } signed)
            rows.Add(new(LanguageService.Get("Punish.Supply"), LanguageService.Get(signed ? "Sign.TodaySigned" : "Sign.TodayNotSigned")));
        foreach (var item in data?.Challenges ?? [])
        {
            if (item?.Display is not { } value || string.IsNullOrWhiteSpace(item.Name)) continue;
            rows.Add(new(string.IsNullOrWhiteSpace(item.Unit) ? item.Name : $"{item.Name} · {item.Unit}", value,
                HomeViewModel.ResolvePunishIconFile(item.Name), item));
        }
        return rows;
    }
}

public sealed record CommanderMetric(string Label, string Value, string? Icon = null, PunishProgress? Progress = null)
{
    public bool IsSupply => Icon is null;
    public string? ImageUrl => Icon is null ? null : HomeViewModel.PgrIcon(Icon);
    public bool HasFraction => Fraction.HasValue;
    public double? Fraction => Progress is { Current: >= 0, Total: > 0 }
        ? Math.Min(1, (double)Progress.Current.Value / Progress.Total.Value) : null;
}

public sealed class CommanderOption(GameRoilDataItem role)
{
    internal GameRoilDataItem Role { get; } = role;
    public string Name => string.IsNullOrWhiteSpace(Role.RoleName) ? LanguageService.Get("Sign.UnknownRole") : Role.RoleName;
    public string Identity => $"{Role.ServerName ?? Role.ServerId}  ·  UID {Role.RoleId}";
    public string Label => $"{Name}  ·  {Identity}";
    public string? AvatarUrl => PunishRolesViewModel.HttpsImage(Role.HeadPhotoUrl) ?? PunishRolesViewModel.HttpsImage(Role.GameHeadUrl);
    public string Level => Role.GameLevel ?? "—";
    public string Members => Role.RoleNum is >= 0 ? Role.RoleNum.ToString()! : "—";
    public string Score => Role.RoleScore ?? "—";
    public string Coatings => Role.FashionCollectionPercent is >= 0 and <= 1 ? $"{Role.FashionCollectionPercent * 100:0.#}%" : "—";
}
