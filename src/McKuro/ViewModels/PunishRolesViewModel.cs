using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Wiki;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>战双指挥官信息仅在本页内存中保留。公开图鉴不依赖登录，也不是个人拥有列表。</summary>
public sealed partial class PunishRolesViewModel(
    IKuroClient client, Func<KuroAccount?> currentAccount, WikiClient wiki,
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
            ClearCollection();
            SetSelection(value);
            commanders.Select(value.Role);
            if (TabIndex is > 0 and < CatalogueTab) CollectionLoad = LoadCollectionAsync();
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
        if (!HasSelection && !IsBusy) CurrentLoad = LoadAsync();
        else if (HasSelection && value != 0) CollectionLoad = LoadCollectionAsync();
    }

    public override void SetPageActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        ResetAccount();
        if (LoggedIn && TabIndex != CatalogueTab) CurrentLoad = LoadAsync();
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
    }

    private void SetSelection(CommanderOption? value)
    {
        if (SetProperty(ref _selected, value, nameof(Selected))) OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void Sync()
    {
        if (_active && LoggedIn && !IsBusy && TabIndex == 0) CurrentLoad = LoadAsync(forceRefresh: true);
    }

    private async Task LoadAsync(bool forceRefresh = false)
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

        ClearCommanders();
        IsBusy = true;
        StatusText = LanguageService.Get("Punish.Loading");
        try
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
            SetSelection(Commanders.Single(c => ReferenceEquals(c.Role, selectedRole)));
            StatusText = "";
            if (TabIndex is > 0 and < CatalogueTab) CollectionLoad = LoadCollectionAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
        {
            if (IsCurrent()) StatusText = LanguageService.Get("Punish.Failed");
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
