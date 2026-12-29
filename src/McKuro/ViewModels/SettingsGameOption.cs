using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed class SettingsGameOption : ObservableObject
{
    private readonly SettingsViewModel _owner;
    internal SettingsGameOption(SettingsViewModel owner, IGameModule module)
    {
        _owner = owner;
        Game = module.Profile.Game;
        Key = module.Key;
        Name = module.ShortName;
    }

    public KuroGame Game { get; }
    public string Key { get; }
    public string Name { get; }
    public string ToggleName => Key + "GameEnabledSwitch";
    public bool Enabled
    {
        get => AppServices.Settings.Current.IsGameEnabled(Game);
        set => _owner.SetGameEnabled(Game, value);
    }
    public bool CanToggle => !Enabled || _owner.HasMultipleGames;
    public bool IsSelected => _owner.EditingGame == Game;
    public IRelayCommand<string> SelectCommand => _owner.SelectSettingsGameCommand;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(IsSelected));
    }
}
