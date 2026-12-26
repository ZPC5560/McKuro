using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed partial class SettingsViewModel
{
    private bool _suppressPackageTypeChanges;

    [ObservableProperty] private bool _syncPackageTypeToGame;
    [ObservableProperty] private int _packageTypePreferenceIndex;
    [ObservableProperty] private string _packageTypeStatusText = "";
    [ObservableProperty] private bool _hasPackageTypeStatus;

    public IReadOnlyList<string> PackageTypeOptions { get; } =
        [LanguageService.Get("P4.PackageType.Full"), LanguageService.Get("P4.PackageType.Minimal")];

    public bool ShowPackageTypeStatus => IsWavesSelected && HasPackageTypeStatus;
    public bool ShowPackageTypeOptions => IsWavesSelected && SyncPackageTypeToGame;

    partial void OnPackageTypeStatusTextChanged(string value)
    {
        HasPackageTypeStatus = value.Length > 0;
        OnPropertyChanged(nameof(ShowPackageTypeStatus));
    }

    partial void OnSyncPackageTypeToGameChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowPackageTypeOptions));
        if (_suppressPackageTypeChanges) return;
        AppServices.Settings.Current.SyncPackageTypeToGame = value;
        AppServices.Settings.Save();
        _ = ApplyPackageTypeSelectionAsync();
    }

    partial void OnPackageTypePreferenceIndexChanged(int value)
    {
        if (_suppressPackageTypeChanges) return;
        if (value is not (0 or 1)) return;
        AppServices.Settings.Current.PackageTypePreference = value == 1 ? "min" : "max";
        AppServices.Settings.Save();
        if (SyncPackageTypeToGame) _ = ApplyPackageTypeSelectionAsync();
    }

    private void InitializePackageTypeState()
    {
        var s = AppServices.Settings.Current;
        _suppressPackageTypeChanges = true;
        try
        {
            SyncPackageTypeToGame = s.SyncPackageTypeToGame;
            PackageTypePreferenceIndex = s.PackageTypePreference == "min" ? 1 : 0;
        }
        finally { _suppressPackageTypeChanges = false; }
        PackageTypeStatusText = LanguageService.Get("P4.Status.Default");
    }

    [RelayCommand]
    private async Task ApplyPackageTypeSelectionAsync()
    {
        var s = AppServices.Settings.Current;
        if (!s.SyncPackageTypeToGame)
        {
            PackageTypeStatusText = LanguageService.Get("P4.Status.Disabled");
            return;
        }
        var spec = PackageTypePreferenceIndex == 1 ? PredownloadSpec.Minimal : PredownloadSpec.Full;
        var ok = await AppServices.GameUpdater.ApplyPackageTypePreferenceAsync(spec);
        var landed = AppServices.GameUpdater.GetLandedPackageTypeSync();
        PackageTypeStatusText = ok
            ? LanguageService.Format("P4.Status.Applied", LanguageService.Get(spec == PredownloadSpec.Minimal ? "P4.PackageType.Minimal" : "P4.PackageType.Full"))
            : landed != PackageTypeSyncPolicy.FromPredownloadSpec(spec)
                ? LanguageService.Get("P4.Status.NotLanded")
                : LanguageService.Get("P4.Status.StateWriteFailedParamOk");
    }
}
