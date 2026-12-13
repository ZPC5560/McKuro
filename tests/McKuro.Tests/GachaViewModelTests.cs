using McKuro.Core.Models.Gacha;
using McKuro.ViewModels;

namespace McKuro.Tests;

public sealed class GachaViewModelTests
{
    [Fact]
    public void TablePaging_ReversesSinglePoolAndClampsPageWhenSwitchingToSmallerPool()
    {
        var roles = Pool(CardPoolType.RoleActivity, Pull("R1", 1), Pull("R2", 2), Pull("R3", 3), Pull("R4", 4), Pull("R5", 5));
        var weapons = Pool(CardPoolType.WeaponsActivity, Pull("W1", 1), Pull("W2", 2));
        var vm = new GachaViewModel { TablePageSize = 2 };
        vm.ApplyAnalysis(new GachaAnalysisResult { PlayerId = "player", Pools = [roles, weapons] });

        Assert.Equal(roles.DisplayName, vm.SelectedTablePool);
        Assert.Equal(5, vm.TableTotalCount);
        Assert.Equal(3, vm.TableTotalPages);
        Assert.False(vm.CanTablePrev);
        Assert.True(vm.CanTableNext);
        Assert.Equal(new[] { "R5", "R4" }, vm.TableRecords.Select(p => p.Record.Name));

        vm.TableNextCommand.Execute(null);
        Assert.Equal(new[] { "R3", "R2" }, vm.TableRecords.Select(p => p.Record.Name));
        vm.TableLastCommand.Execute(null);
        Assert.Equal("R1", Assert.Single(vm.TableRecords).Record.Name);
        Assert.False(vm.CanTableNext);

        vm.SelectedTablePool = weapons.DisplayName;
        Assert.Equal(1, vm.TableCurrentPage);
        Assert.Equal(1, vm.TableTotalPages);
        Assert.Equal(2, vm.TableTotalCount);
        Assert.False(vm.CanTablePrev);
        Assert.False(vm.CanTableNext);
        Assert.Equal(new[] { "W2", "W1" }, vm.TableRecords.Select(p => p.Record.Name));
    }

    [Fact]
    public void TablePaging_MergedOrderKeepsTimeAndIndexAndRefreshesWithAnalysis()
    {
        var vm = new GachaViewModel { TablePageSize = 2 };
        vm.ApplyAnalysis(new GachaAnalysisResult
        {
            PlayerId = "player",
            Pools =
            [
                Pool(CardPoolType.RoleActivity, Pull("R1", 1), Pull("R2", 2)),
                Pool(CardPoolType.WeaponsActivity, Pull("W1", 1, "2026-01-02")),
            ],
        });

        vm.SelectedTablePool = "all-pools-test-filter";
        Assert.Equal(new[] { "W1", "R2" }, vm.TableRecords.Select(p => p.Record.Name));
        vm.TableNextCommand.Execute(null);
        Assert.Equal("R1", Assert.Single(vm.TableRecords).Record.Name);

        vm.ApplyAnalysis(new GachaAnalysisResult
        {
            PlayerId = "another-player",
            Pools = [Pool(CardPoolType.RoleActivity, Pull("new", 1))],
        });
        vm.SelectedTablePool = "all-pools-test-filter";
        Assert.Equal(1, vm.TableTotalCount);
        Assert.Equal("new", Assert.Single(vm.TableRecords).Record.Name);
    }

    private static PoolStats Pool(CardPoolType type, params GachaPullEntry[] entries) => new()
    {
        PoolType = type,
        TotalPulls = entries.Length,
        PullEntries = entries,
    };

    private static GachaPullEntry Pull(string name, int index, string time = "2026-01-01") => new()
    {
        Index = index,
        Record = new GachaRecord { Name = name, Time = time },
    };
}
