using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Services.Kuro;

/// <summary>库街区账号管理(登录态持久化)。</summary>
public sealed class KuroAccountService
{
    private readonly SettingsService _settings;
    private readonly KuroGame? _managedGame;

    public KuroAccountService(SettingsService settings)
    {
        _settings = settings;
    }

    private KuroAccountService(SettingsService settings, KuroGame game) : this(settings) => _managedGame = game;

    // 账号页可以管理非首页游戏，所有读取、写入和共享操作都限定到同一个游戏。
    public KuroAccountService ForManagement(KuroGame game) => new(_settings, game);

    public KuroGame SelectedGame => _managedGame ?? (_settings.Current.SelectedGame == 1 ? KuroGame.Punish : KuroGame.Waves);

    private List<KuroAccount> Accounts(KuroGame game) => game == KuroGame.Punish
        ? _settings.Current.PunishKuroAccounts : _settings.Current.KuroAccounts;

    public IReadOnlyList<KuroAccount> GetAccounts() => Accounts(SelectedGame);

    public KuroAccount? ForGame(KuroGame game)
    {
        var settings = _settings.Current;
        if (!(game == KuroGame.Punish ? settings.PunishGameEnabled : settings.WavesGameEnabled)) return null;
        var id = game == KuroGame.Punish ? settings.CurrentPunishKuroUserId : settings.CurrentKuroUserId;
        if (string.IsNullOrWhiteSpace(id)) return null;
        var account = Accounts(game).FirstOrDefault(a => a.UserId == id);
        if (account is not null) EnsureStableDeviceId(account);
        return account;
    }

    public KuroAccount? Current
    {
        get => ForGame(SelectedGame);
        set
        {
            var settings = _settings.Current;
            if (SelectedGame == KuroGame.Punish)
            {
                if (settings.CurrentPunishKuroUserId != value?.UserId)
                {
                    settings.PunishSelectedCommanderId = "";
                    if (settings.PunishHomeBoundCommanderId.StartsWith("cmd:", StringComparison.Ordinal))
                        settings.PunishHomeBoundCommanderId = "";
                }
                settings.CurrentPunishKuroUserId = value is null ? "" : value.UserId;
            }
            else
            {
                if (settings.CurrentKuroUserId != value?.UserId) settings.RoleId = "";
                settings.CurrentKuroUserId = value is null ? "" : value.UserId;
                settings.KujiequToken = value is null ? "" : value.Token;
            }
            _settings.Save();
        }
    }

    public KuroAccount? OtherAccount => ForGame(SelectedGame == KuroGame.Punish ? KuroGame.Waves : KuroGame.Punish);

    public bool CanShare => _settings.Current.WavesGameEnabled && _settings.Current.PunishGameEnabled
        && Current is null && OtherAccount is { } other && !string.IsNullOrWhiteSpace(other.Token);

    public KuroAccount? ShareOtherAccount()
    {
        if (!CanShare || OtherAccount is not { } source) return null;
        var account = new KuroAccount
        {
            UserId = source.UserId, Token = source.Token, Mobile = source.Mobile,
            Nickname = source.Nickname, DeviceId = source.DeviceId, IsTokenLogin = source.IsTokenLogin,
        };
        AddOrUpdate(account);
        return account;
    }

    public async Task<bool> VerifyTokenAsync(IKuroClient client, KuroAccount account, CancellationToken ct)
    {
        if (!await client.IsLoginAsync(account, ct)) return false;
        var game = SelectedGame == KuroGame.Punish ? KuroGameType.Punish : KuroGameType.Waves;
        // mineV2 可以查询其他用户的主页，必须用当前登录态绑定的角色确认身份。
        var result = await client.GetGamerAsync(account, (int)game, ct);
        return result is { Code: 200, Success: not false, Data: { Count: > 0 } roles }
            && roles.All(role => role.GameId == (int)game && role.UserId == account.UserId && !string.IsNullOrWhiteSpace(role.RoleId));
    }

    public void AddOrUpdate(KuroAccount account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account.UserId);
        EnsureStableDeviceId(account);
        var accounts = Accounts(SelectedGame);
        var index = accounts.FindIndex(a => a.UserId == account.UserId);
        if (index >= 0) accounts[index] = account;
        else accounts.Add(account);

        // 同一 UID 重新登录时同步登录态，不改变另一款游戏的选中账号或角色。
        if (OtherAccount is { } other && other.UserId == account.UserId)
        {
            other.Token = account.Token;
            other.DeviceId = account.DeviceId;
            other.IsTokenLogin = account.IsTokenLogin;
            if (SelectedGame == KuroGame.Punish) _settings.Current.KujiequToken = account.Token;
        }
        Current = account;
    }

    /// <summary>确保账号 DeviceId 为稳定设备 ID(空/变化时统一,避免 did 不稳定触发极验风控)。</summary>
    private void EnsureStableDeviceId(KuroAccount account)
    {
        if (account.IsTokenLogin) return;
        var stable = _settings.Current.StableDeviceId;
        if (string.IsNullOrEmpty(stable))
        {
            stable = KuroClient.NewDeviceId();
            _settings.Current.StableDeviceId = stable;
            _settings.Save();
        }
        if (string.IsNullOrEmpty(account.DeviceId) || !string.Equals(account.DeviceId, stable, StringComparison.Ordinal))
        {
            account.DeviceId = stable;
            _settings.Save();
        }
    }

    /// <summary>移除账号。</summary>
    public void Remove(string userId)
    {
        var current = Current;
        Accounts(SelectedGame).RemoveAll(a => a.UserId == userId);
        if (current?.UserId == userId) Current = null;
        else _settings.Save();
    }
}
