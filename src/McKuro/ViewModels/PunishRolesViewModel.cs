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
    IKuroClient client, Func<KuroAccount?> currentAccount, WikiClient wiki, IMessenger messenger) : ViewModelBase
{
    public PunishCatalogueViewModel Catalogue { get; } = new(wiki);
    private bool _active;
    private CancellationTokenSource? _request;
    private KuroAccount? _owner;

    [ObservableProperty] private int _tabIndex;
    [ObservableProperty] private bool _loggedIn;
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _statusText = "";
    public bool HasStatus => StatusText.Length != 0;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private IReadOnlyList<CommanderOption> _commanders = [];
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

    partial void OnTabIndexChanged(int value) => Catalogue.SetPageActive(_active && value == 1);

    public override void SetPageActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        ResetAccount();
        Catalogue.SetPageActive(active && TabIndex == 1);
    }

    internal void ResetAccount()
    {
        CancelRequest();
        ClearCommanders();
        var account = _active ? currentAccount() : null;
        LoggedIn = account != null && !string.IsNullOrWhiteSpace(account.UserId) && !string.IsNullOrWhiteSpace(account.Token);
        AccountName = LoggedIn ? (string.IsNullOrWhiteSpace(account!.Nickname) ? account.UserId : account.Nickname) : "";
        StatusText = LanguageService.Get(LoggedIn ? "Punish.SyncHint" : "Roles.NotLoggedIn");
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
        if (_active && !IsBusy && TabIndex == 0) CurrentLoad = LoadAsync(null);
    }

    // 一次同步只查一名指挥官。切服允许打断上一个查询，延迟返回的旧请求不能改动选择、文案或忙碌态。
    private async Task LoadAsync(CommanderOption? selection)
    {
        var account = currentAccount();
        if (account is null || string.IsNullOrWhiteSpace(account.UserId) || string.IsNullOrWhiteSpace(account.Token))
        {
            ResetAccount();
            return;
        }
        var userId = account.UserId;
        var previous = ReferenceEquals(account, _owner) ? Selected?.Role : null;
        CancelRequest();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _request = request;
        bool IsCurrent() => ReferenceEquals(request, _request) && ReferenceEquals(currentAccount(), account)
            && account.UserId == userId;

        if (selection is null) ClearCommanders();
        Progress = [];
        IsBusy = true;
        StatusText = LanguageService.Get("Punish.Loading");
        try
        {
            if (selection is null)
            {
                var roles = await client.GetPunishCommandersAsync(account, request.Token);
                if (!IsCurrent()) return;
                request.Token.ThrowIfCancellationRequested();
                if (roles is not { Count: > 0 })
                {
                    StatusText = LanguageService.Get(roles is null ? "Punish.Failed" : "Punish.Empty");
                    return;
                }
                _owner = account;
                Commanders = roles.Select(role => new CommanderOption(role)).ToArray();
                var savedKey = McKuro.Services.AppServices.Settings.Current.PunishSelectedCommanderId;
                selection = Commanders.FirstOrDefault(c => previous is not null && c.Role.RoleId == previous.RoleId
                    && c.Role.ServerId == previous.ServerId)
                    ?? Commanders.FirstOrDefault(c => PunishCommanderService.KeyOf(c.Role) == savedKey)
                    ?? Commanders[0];
            }
            SetSelection(selection);
            // 与账号页/首页共享当前选中的战双指挥官（不触碰鸣潮 settings.RoleId）。
            AppServices.PunishCommanders.Select(selection.Role);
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
        void Add(string key, PunishProgress? item)
        {
            if (item?.Display is { } value) rows.Add(new(LanguageService.Get(key), value));
        }
        Add("Punish.Serum", data?.Serum);
        Add("Punish.Dorm", data?.Dorm);
        Add("Punish.Active", data?.Activity);
        if (data?.HasSignIn is { } signed)
            rows.Add(new(LanguageService.Get("Punish.Supply"), LanguageService.Get(signed ? "Sign.TodaySigned" : "Sign.TodayNotSigned")));
        foreach (var item in data?.Challenges ?? [])
        {
            if (item?.Display is not { } value || string.IsNullOrWhiteSpace(item.Name)) continue;
            rows.Add(new(string.IsNullOrWhiteSpace(item.Unit) ? item.Name : $"{item.Name} · {item.Unit}", value));
        }
        return rows;
    }
}

public sealed record CommanderMetric(string Label, string Value);

public sealed class CommanderOption(GameRoilDataItem role)
{
    internal GameRoilDataItem Role { get; } = role;
    public string Label => $"{Role.RoleName ?? LanguageService.Get("Sign.UnknownRole")}  ·  {Role.ServerName ?? Role.ServerId}  ·  {Role.RoleId}";
    public string Level => Role.GameLevel ?? "—";
    public string Members => Role.RoleNum is >= 0 ? Role.RoleNum.ToString()! : "—";
    public string Score => Role.RoleScore ?? "—";
    public string Coatings => Role.FashionCollectionPercent is >= 0 and <= 1 ? $"{Role.FashionCollectionPercent * 100:0.#}%" : "—";
}
