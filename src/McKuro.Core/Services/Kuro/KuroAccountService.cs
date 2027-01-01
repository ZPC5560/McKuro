using System.Globalization;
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

    private KuroAccountService(SettingsService settings, KuroGame game) : this(settings) => _managedGame = RequireSupported(game);

    private KuroGame RequireSupported(KuroGame game) => _settings.Profile(game).Game;

    private ModuleGameSettings Module(KuroGame game) => (ModuleGameSettings)_settings.Current.ForGame(game);

    // 账号页可以管理非首页游戏，所有读取、写入和共享操作都限定到同一个游戏。
    public KuroAccountService ForManagement(KuroGame game) => new(_settings, game);

    public KuroGame SelectedGame => _managedGame ?? RequireSupported((KuroGame)_settings.Current.SelectedGame);

    private List<KuroAccount> Accounts(KuroGame game) => game switch
    {
        KuroGame.Waves => _settings.Current.KuroAccounts,
        KuroGame.Punish => _settings.Current.PunishKuroAccounts,
        _ => Module(game).Accounts,
    };

    public IReadOnlyList<KuroAccount> GetAccounts() => Accounts(SelectedGame);

    public KuroAccount? ForGame(KuroGame game)
    {
        RequireSupported(game);
        var settings = _settings.Current;
        if (!settings.IsGameEnabled(game)) return null;
        var id = game switch
        {
            KuroGame.Waves => settings.CurrentKuroUserId,
            KuroGame.Punish => settings.CurrentPunishKuroUserId,
            _ => Module(game).CurrentUserId,
        };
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
                    settings.PunishPlayTimeRoleKey = "";
                    if (settings.PunishHomeBoundCommanderId.StartsWith("cmd:", StringComparison.Ordinal))
                        settings.PunishHomeBoundCommanderId = "";
                }
                settings.CurrentPunishKuroUserId = value is null ? "" : value.UserId;
            }
            else if (SelectedGame == KuroGame.Waves)
            {
                if (settings.CurrentKuroUserId != value?.UserId) settings.RoleId = "";
                settings.CurrentKuroUserId = value is null ? "" : value.UserId;
                settings.KujiequToken = value is null ? "" : value.Token;
            }
            else
            {
                var module = Module(SelectedGame);
                if (module.CurrentUserId != value?.UserId) module.RoleId = "";
                module.CurrentUserId = value is null ? "" : value.UserId;
            }
            _settings.Save();
        }
    }

    public KuroAccount? OtherAccount => SelectedGame switch
    {
        KuroGame.Waves => ForGame(KuroGame.Punish),
        KuroGame.Punish => ForGame(KuroGame.Waves),
        _ => null,
    };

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

    /// <summary>从登录态的绑定角色确认库街区用户 ID。手填 ID 必须匹配，留空时仅在校验通过后补全。</summary>
    public async Task<bool> VerifyTokenAsync(IKuroClient client, KuroAccount account, CancellationToken ct, string? expectedRoleId = null)
    {
        var game = _settings.Profile(SelectedGame).CommunityGameId
            ?? throw new NotSupportedException($"未配置库街区游戏编号: {SelectedGame}");
        // mineV2 也能查询他人主页。只能从当前会话的角色列表取 userId，不能用游戏特征码 roleId。
        var result = await client.GetGamerAsync(account, game, ct);
        if (result is not { Code: 200, Success: not false, Data: { Count: > 0 } roles }) return false;
        var owner = roles[0]?.UserId;
        if (!long.TryParse(owner, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0
            || (account.UserId.Length > 0 && account.UserId != owner)
            || roles.Any(role => role is null || role.GameId != game || role.UserId != owner || string.IsNullOrWhiteSpace(role.RoleId))
            || (expectedRoleId is not null && !roles.Any(role => role.RoleId == expectedRoleId)))
            return false;

        var candidate = new KuroAccount { UserId = owner, Token = account.Token, DeviceId = account.DeviceId, IsTokenLogin = true };
        if (await client.GetWavesMineAsync(candidate, ct) is not { Code: 200, Success: true }) return false;
        account.UserId = owner;
        return true;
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
