namespace McKuro.Core.Services.Game;

internal static class GameCatalogExtensions
{
    public static GameChannelProfile? ResolveChannelOrNull(this IGameCatalog catalog, KuroGame game, GameServerType server) =>
        catalog.Get(game).FindChannel(server);
}
