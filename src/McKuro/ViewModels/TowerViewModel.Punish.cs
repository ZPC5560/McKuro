using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed partial class TowerViewModel
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRecordRole))]
    private GameRoilDataItem? _recordRole;
    public bool HasRecordRole => RecordRole is not null;
    private CancellationTokenSource? _recordRequest;
    [ObservableProperty] private int _recordTab;
    [ObservableProperty] private string? _recordStatus;
    [ObservableProperty] private IReadOnlyList<PunishInfoRow> _recordRows = [];

    partial void OnRecordTabChanged(int value)
    {
        if (value is >= 0 and <= 3 && RecordRole is not null)
            _ = LoadRecordAsync();
    }

    private void ClearRecord()
    {
        _recordRequest?.Cancel();
        _recordRequest = null;
        RecordRole = null;
        RecordStatus = null;
        RecordRows = [];
    }

    [RelayCommand]
    private void RefreshRecord()
    {
        if (_recordRequest is not null || !IsPageActive || !IsPunishSelected) return;
        _ = LoadRecordAsync();
    }

    private async Task LoadRecordAsync()
    {
        var role = RecordRole;
        var account = AppServices.KuroAccounts.ForGame(KuroGame.Punish);
        if (!IsPageActive || !IsPunishSelected || role is null || account is null || account.UserId != role.UserId) return;
        _recordRequest?.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _recordRequest = request;
        RecordRows = [];
        RecordStatus = LanguageService.Get("Tower.Punish.Loading");
        var mode = (PunishRecord)RecordTab;
        bool IsCurrent() => ReferenceEquals(_recordRequest, request) &&
            ReferenceEquals(AppServices.KuroAccounts.ForGame(KuroGame.Punish), account);
        try
        {
            var record = await AppServices.Kuro.GetPunishRecordAsync(account, role, mode, request.Token);
            if (!IsCurrent()) return;
            request.Token.ThrowIfCancellationRequested();
            RecordStatus = RecordMessage(record);
            if (record is null || RecordStatus is not null) return;
            if (role.ServerId is { Length: > 0 } serverId && role.RoleId is { Length: > 0 } playerId)
                AppServices.CompanionSnapshots?.CapturePunishChallenge(account.UserId, serverId, playerId, role.RoleName, mode, record);
            RecordRows = ToRecordRows(record, mode);
            if (RecordRows.Count == 0) RecordStatus = LanguageService.Get("Punish.NoItems");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or IOException or ArgumentException)
        {
            if (IsCurrent()) RecordStatus = LanguageService.Get("Punish.BoxFailed");
        }
        finally
        {
            if (ReferenceEquals(_recordRequest, request))
            {
                if (!IsCurrent()) ClearRecord();
                _recordRequest = null;
            }
        }
    }

    internal static string? RecordMessage(PunishBattleRecord? record) => record switch
    {
        null => LanguageService.Get("Punish.BoxFailed"),
        { Show: false } => LanguageService.Get("Punish.Private"),
        { IsUnlock: false } => LanguageService.Get("Punish.Locked"),
        { IsOpen: false } => LanguageService.Get("Punish.NotOpen"),
        { ChooseArea: false, PrisonerCage: null } => LanguageService.Get("Punish.StatusUnselected"),
        _ => null,
    };

    internal static List<PunishInfoRow> ToRecordRows(PunishBattleRecord record, PunishRecord mode)
    {
        var rows = new List<PunishInfoRow>();
        void Add(string key, int? value)
        {
            if (value.HasValue) rows.Add(new(LanguageService.Get(key), value.Value.ToString()));
        }
        void AddStage(PunishStage? stage)
        {
            if (stage is { StageName.Length: > 0, Point: { } point })
                rows.Add(new(stage.StageName, point.ToString(), stage.StageIconUrl));
        }

        var area = mode == PunishRecord.Area ? record.GroupName : record.ChallengeArea;
        var difficulty = mode == PunishRecord.Area ? record.GroupLevel : record.ChallengeLevel;
        if (!string.IsNullOrWhiteSpace(area)) rows.Add(new(area, difficulty));
        else if (!string.IsNullOrWhiteSpace(difficulty)) rows.Add(new(LanguageService.Get("Punish.Difficulty"), difficulty));

        if (mode is PunishRecord.Area or PunishRecord.PrisonerCage)
        {
            var fight = mode == PunishRecord.Area ? record.AreaInfo : record.PrisonerCage;
            Add("Tower.SeasonScore", fight?.TotalPoint);
            Add("Punish.Attempts", fight?.TotalChallengeTimes);
            foreach (var stage in fight?.StageFightInfoList ?? []) AddStage(stage);
            foreach (var boss in fight?.BossFightInfoList ?? [])
            {
                if (boss?.Boss?.Name is { Length: > 0 } name)
                    rows.Add(new(name, boss.TotalPoint?.ToString(), boss.Boss.IconUrl));
                foreach (var stage in boss?.StageInfoList ?? []) AddStage(stage);
            }
            if (record.FightHardZone is { Boss.Name: { Length: > 0 } hard } zone)
                rows.Add(new(hard, zone.TotalPoint?.ToString(), zone.Boss.IconUrl));
        }
        else if (mode == PunishRecord.Transfinite)
        {
            Add("Punish.Progress", record.Process);
            Add("Punish.Operators", record.OperatorCount);
            foreach (var member in record.CharacterList ?? [])
                if (member?.BodyName is { Length: > 0 } name)
                    rows.Add(new(name, new OwnedFrame(member).Summary, member.IconUrl));
        }
        else
        {
            foreach (var group in record.GroupList ?? [])
            {
                if (group?.GroupName is not { Length: > 0 } name) continue;
                var result = group switch
                {
                    { IsUnlock: false } => LanguageService.Get("Punish.Locked"),
                    { Pass: true } => LanguageService.Get("Tower.Holo.TierCleared"),
                    { Pass: false } => LanguageService.Get("Tower.Holo.TierNotCleared"),
                    _ => null,
                };
                rows.Add(new(name, result));
            }
        }
        return rows;
    }
}
