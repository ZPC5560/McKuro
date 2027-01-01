using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Models.Kuro;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed record PunishInfoRow(string Name, string? Value, string? Icon = null)
{
    public string? ImageUrl => PunishRolesViewModel.HttpsImage(Icon);
}

public sealed record PunishEquipmentSection(string Title, IReadOnlyList<PunishInfoRow> Items, string? Note = null);

public sealed record OwnedFrame(PunishFrame Frame)
{
    public string? ImageUrl => PunishRolesViewModel.HttpsImage(Frame.IconUrl);
    public string[] Categories { get; } = string.Join(',', Frame.Element, Frame.Effect, Frame.Career, Frame.Grade)
        .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public string? Power => Frame.FightAbility is { } score ? LanguageService.Format("Punish.Power", score) : null;
    public string? Level => Frame.Level is { } level ? $"Lv. {level}" : null;
    public string Summary => string.Join("  ·  ", new[] { Frame.Grade, Level }.Where(x => !string.IsNullOrWhiteSpace(x)));
    public string Attributes => string.Join("  ·  ", new[] { Frame.Element, Frame.Effect }
        .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
}

public sealed partial class PunishRolesViewModel
{
    private CancellationTokenSource? _collectionRequest;
    internal Task CollectionLoad { get; private set; } = Task.CompletedTask;
    private OwnedFrame[] _roster = [];
    [ObservableProperty] private IReadOnlyList<OwnedFrame> _frames = [];
    [ObservableProperty] private string[] _frameCategories = [];
    [ObservableProperty] private int _categoryIndex = -1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SkinRows))]
    private IReadOnlyList<PunishInfoRow> _skins = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SkinRows))]
    private int _skinColumns = 4;
    public IEnumerable<PunishInfoRow[]> SkinRows => Skins.Chunk(SkinColumns);
    [ObservableProperty] private IReadOnlyList<PunishEquipmentSection> _equipment = [];
    [ObservableProperty] private string? _frameCareer;
    [ObservableProperty] private string? _collectionStatus;
    [ObservableProperty] private string? _buildStatus;
    [ObservableProperty] private string? _collectionCount;
    private OwnedFrame? _pickedFrame;

    partial void OnCategoryIndexChanged(int value)
    {
        if (value < 0 || value >= FrameCategories.Length) return;
        Frames = value == 0 ? _roster : _roster.Where(f => f.Categories.Contains(FrameCategories[value])).ToArray();
        if (PickedFrame is not null && !Frames.Contains(PickedFrame))
        {
            ClearBuild();
            BuildStatus = LanguageService.Get("Punish.PickFrame");
        }
        CollectionCount = LanguageService.Format("Punish.FrameCount", Frames.Count);
    }

    public bool HasPickedFrame => PickedFrame is not null;

    public OwnedFrame? PickedFrame
    {
        get => _pickedFrame;
        set
        {
            if (value is null || TabIndex != 0 || !Frames.Contains(value) || !SetProperty(ref _pickedFrame, value)) return;
            OnPropertyChanged(nameof(HasPickedFrame));
            CollectionLoad = LoadCollectionAsync(value);
        }
    }

    internal static string? HttpsImage(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? url : null;

    private void ClearBuild()
    {
        _collectionRequest?.Cancel();
        _collectionRequest = null;
        if (SetProperty(ref _pickedFrame, null, nameof(PickedFrame))) OnPropertyChanged(nameof(HasPickedFrame));
        Equipment = [];
        FrameCareer = null;
        BuildStatus = null;
    }

    private void ClearCollection()
    {
        ClearBuild();
        _roster = [];
        CategoryIndex = -1;
        FrameCategories = [];
        Frames = [];
        Skins = [];
        CollectionCount = CollectionStatus = null;
    }

    [RelayCommand]
    private void ReloadCollection()
    {
        if (_collectionRequest is not null || !_active || TabIndex <= 0) return;
        if (!HasSelection && !IsBusy) CurrentLoad = LoadAsync(forceRefresh: true);
        else CollectionLoad = LoadCollectionAsync();
    }

    private async Task LoadCollectionAsync(OwnedFrame? frame = null)
    {
        if (!_active || Selected is not { } selected || _owner is not { } owner) return;
        if (!ReferenceEquals(currentAccount(), owner)) { ResetAccount(); return; }
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        if (frame is null)
        {
            ClearCollection();
            CollectionStatus = LanguageService.Get("Punish.Loading");
        }
        else
        {
            _collectionRequest?.Cancel();
            Equipment = [];
            FrameCareer = frame.Frame.Career;
            BuildStatus = LanguageService.Get("Punish.Loading");
        }
        _collectionRequest = request;
        bool IsCurrent() => ReferenceEquals(request, _collectionRequest) && ReferenceEquals(currentAccount(), owner)
            && ReferenceEquals(Selected, selected) && owner.UserId == selected.Role.UserId;
        void Error(string key)
        {
            if (frame is null) CollectionStatus = LanguageService.Get(key);
            else BuildStatus = LanguageService.Get(key);
        }
        try
        {
            PunishBox? box;
            if (frame is not null)
                box = await client.GetPunishBuildAsync(owner, selected.Role, frame.Frame.BodyId, request.Token);
            else if (TabIndex == 0)
                box = await client.GetPunishRosterAsync(owner, selected.Role, request.Token);
            else
                box = await client.GetPunishFashionAsync(owner, selected.Role, TabIndex == 2, request.Token);
            if (!IsCurrent()) return;
            request.Token.ThrowIfCancellationRequested();
            switch (box)
            {
                case { Show: false }:
                    Error("Punish.Private");
                    break;
                case PunishRoster { CharacterList: { } list } roster:
                    if (selected.Role.ServerId is { Length: > 0 } rosterServer && selected.Role.RoleId is { Length: > 0 } rosterPlayer)
                        AppServices.CompanionSnapshots?.CapturePunishRoster(owner.UserId, rosterServer, rosterPlayer, selected.Role.RoleName, roster);
                    _roster = list.Where(c => c is { BodyId: > 0 } && !string.IsNullOrWhiteSpace(c.BodyName))
                        .DistinctBy(c => c.BodyId).OrderByDescending(c => c.FightAbility).Select(c => new OwnedFrame(c)).ToArray();
                    Frames = _roster;
                    if (Frames.Count > 0)
                    {
                        FrameCategories = [LanguageService.Get("Punish.AllCategories"), .. Frames.SelectMany(f => f.Categories).Distinct().Order()];
                        CategoryIndex = 0;
                    }
                    CollectionStatus = Frames.Count > 0 ? null : LanguageService.Get(list.Count > 0 ? "Punish.BoxFailed" : "Punish.NoItems");
                    BuildStatus = Frames.Count > 0 ? LanguageService.Get("Punish.PickFrame") : null;
                    break;
                case PunishFashion { FashionList: { } skins } fashion:
                    Skins = skins.Where(c => c is not null && !string.IsNullOrWhiteSpace(c.SkinName))
                        .Select(c => new PunishInfoRow(c.SkinName!, null, c.SkinIcon)).ToArray();
                    if (Skins.Count > 0)
                    {
                        CollectionCount = LanguageService.Format("Punish.SkinCount", Skins.Count);
                        if (fashion.Rate is { } rate)
                            CollectionCount += $"  ·  {rate:0.##}%";
                    }
                    CollectionStatus = Skins.Count > 0 ? null : LanguageService.Get(skins.Count > 0 ? "Punish.BoxFailed" : "Punish.NoItems");
                    break;
                case PunishBuild { Character: { } character } build:
                    if (selected.Role.ServerId is { Length: > 0 } buildServer && selected.Role.RoleId is { Length: > 0 } buildPlayer)
                        AppServices.CompanionSnapshots?.CapturePunishBuild(owner.UserId, buildServer, buildPlayer, selected.Role.RoleName, build, frame?.Frame);
                    if (character.Body?.Career is { Length: > 0 } career) FrameCareer = career;
                    Equipment = ToEquipment(character);
                    BuildStatus = Equipment.Count > 0 || !string.IsNullOrWhiteSpace(FrameCareer)
                        ? null : LanguageService.Get("Punish.NoItems");
                    break;
                default:
                    Error("Punish.BoxFailed");
                    break;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or IOException or ArgumentException)
        {
            if (IsCurrent()) Error("Punish.BoxFailed");
        }
        finally
        {
            if (ReferenceEquals(request, _collectionRequest))
            {
                if (!IsCurrent()) ResetAccount();
                _collectionRequest = null;
            }
        }
    }

    private static List<PunishEquipmentSection> ToEquipment(PunishCharacter character)
    {
        var sections = new List<PunishEquipmentSection>();
        if (character.WeaponInfo is { } weapon)
        {
            var title = LanguageService.Get("Punish.Weapon");
            var note = weapon.OverRunLevel is { } level ? $"{LanguageService.Get("Punish.Overrun")} {level}" : null;
            if (weapon.Weapon is { Name: { Length: > 0 } name } item)
                sections.Add(new(title, [new(title, name, item.IconUrl)], note));
            else if (note is not null)
                sections.Add(new(title, [], note));
            AddGroup("Punish.Resonance", weapon.ResonanceList, showCount: false);
        }
        AddGroup("Punish.Chip", character.ChipSuitList, showCount: true);
        if (character.Partner is { Partner.Name: { Length: > 0 } partner } pet)
        {
            var text = string.Join("  ", new[] { partner, pet.Grade, pet.Level is { } lv ? $"Lv. {lv}" : null }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            var title = LanguageService.Get("Punish.Partner");
            sections.Add(new(title, [new(title, text, pet.Partner.IconUrl)]));
        }
        return sections;

        void AddGroup(string key, List<PunishGear>? gear, bool showCount)
        {
            if (gear is null) return;
            var title = LanguageService.Get(key);
            var items = new List<PunishInfoRow>();
            foreach (var item in gear)
                if (item?.Name is { Length: > 0 } name)
                    items.Add(new(title, showCount && item.Num is { } count ? $"{name} × {count}" : name, item.IconUrl));
            if (items.Count > 0) sections.Add(new(title, items));
        }
    }
}
