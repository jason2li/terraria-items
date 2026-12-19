using System.Text;
using TerrariaItems.Server;
using TerrariaItems.Sync;
using TerrariaItems.Sync.Export;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Tests;

public class DatasetGuardTests
{
    private static Dataset Make(int items, int recipes, int icons = -1) => new()
    {
        Items = Enumerable.Range(1, items).Select(i => new Item { Id = i, Name = "Item " + i, Icon = i <= (icons < 0 ? items : icons) ? $"icons/{i}.png" : null }).ToList(),
        Recipes = Enumerable.Range(1, recipes).Select(i => new Recipe { Id = i, Result = 1 }).ToList(),
    };

    [Fact]
    public void Accepts_a_normal_resync() =>
        Assert.Empty(DatasetGuard.Check(Make(6200, 3970), Make(6185, 3961)));

    [Fact]
    public void Accepts_a_small_drop() =>
        Assert.Empty(DatasetGuard.Check(Make(5800, 3961), Make(6185, 3961)));

    [Fact]
    public void Rejects_a_large_drop_in_items()
    {
        var problems = DatasetGuard.Check(Make(3000, 3961), Make(6185, 3961));
        Assert.Contains(problems, p => p.StartsWith("items fell from 6185 to 3000"));
    }

    [Fact]
    public void Rejects_losing_most_icons() =>
        Assert.Contains(DatasetGuard.Check(Make(6185, 3961, icons: 100), Make(6185, 3961)), p => p.StartsWith("items with icons"));

    [Fact]
    public void Rejects_a_tiny_first_sync() =>
        Assert.Equal(2, DatasetGuard.Check(Make(12, 3), previous: null).Count);

    [Fact]
    public void Drop_limit_is_configurable() =>
        Assert.Empty(DatasetGuard.Check(Make(3000, 3961), Make(6185, 3961), maxDropPercent: 60));
}

public class ScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24), Hour = TimeSpan.FromHours(1);

    [Fact]
    public void First_run_syncs_immediately() =>
        Assert.Equal(Now, Schedule.Next(Now, null, null, Day, Hour));

    [Fact]
    public void First_run_failure_retries_after_the_retry_delay() =>
        Assert.Equal(Now.AddMinutes(50), Schedule.Next(Now, null, Now.AddMinutes(-10), Day, Hour));

    [Fact]
    public void Fresh_data_waits_for_the_interval() =>
        Assert.Equal(Now.AddHours(20), Schedule.Next(Now, Now.AddHours(-4), null, Day, Hour));

    [Fact]
    public void Stale_data_syncs_now() =>
        Assert.Equal(Now, Schedule.Next(Now, Now.AddDays(-3), null, Day, Hour));

    [Fact]
    public void Failure_after_success_retries_sooner_than_the_interval() =>
        Assert.Equal(Now.AddMinutes(30), Schedule.Next(Now, Now.AddDays(-2), Now.AddMinutes(-30), Day, Hour));

    [Fact]
    public void Interval_zero_never_resyncs_existing_data() =>
        Assert.Null(Schedule.Next(Now, Now.AddDays(-30), null, TimeSpan.Zero, Hour));

    [Fact]
    public void Interval_zero_still_does_the_first_sync() =>
        Assert.Equal(Now, Schedule.Next(Now, null, null, TimeSpan.Zero, Hour));
}

public class SiteTests
{
    [Fact]
    public void Index_references_every_asset_with_its_hash()
    {
        var assets = SiteAssets.Build(new Dataset { GeneratedAt = DateTimeOffset.UnixEpoch });
        var index = Encoding.UTF8.GetString(assets.Single(a => a.Name == "index.html").Content);
        foreach (var name in new[] { "data.js", "app.js", "styles.css" })
            Assert.Contains($"=\"{name}?v={assets.Single(a => a.Name == name).Hash}\"", index);
        Assert.Equal("index.html", assets[^1].Name); // written last
    }

    [Fact]
    public void Data_version_changes_with_the_data()
    {
        string DataHash(Dataset d) => SiteAssets.Build(d).Single(a => a.Name == "data.js").Hash;
        var a = new Dataset { Items = [new Item { Id = 1, Name = "Dirt Block" }] };
        var b = new Dataset { Items = [new Item { Id = 1, Name = "Dirt Block" }, new Item { Id = 2, Name = "Stone Block" }] };
        Assert.NotEqual(DataHash(a), DataHash(b));
    }

    [Theory]
    [InlineData("gzip, deflate, br, zstd", "br", true)]
    [InlineData("gzip, deflate", "br", false)]
    [InlineData("br;q=0, gzip", "br", false)]
    [InlineData("br;q=0.5, gzip", "br", true)]
    [InlineData("", "gzip", false)]
    public void Accept_encoding_negotiation(string header, string encoding, bool expected) =>
        Assert.Equal(expected, TerrariaItems.Server.Program.Accepts(header, encoding));
}
