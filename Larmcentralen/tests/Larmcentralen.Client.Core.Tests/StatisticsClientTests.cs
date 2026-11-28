using System.Net;
using System.Text;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>Statistik comes straight from the server (GET /api/statistics); the app keeps none of it.</summary>
public class StatisticsClientTests
{
    private const string Body = """
        {"days":30,"from":"2026-10-29T20:00:00Z","to":"2026-11-28T20:00:00Z","hasPrevious":true,"dataSince":"2026-01-02T08:00:00Z",
         "current":{"total":12,"highOrCritical":3,"withSolution":9},"previous":{"total":10,"highOrCritical":4,"withSolution":7},
         "weeks":[{"year":2026,"week":48,"start":"2026-11-22T23:00:00Z","count":5,"inProgress":true}],
         "heatmap":[1,2,3],
         "topAlarms":[{"alarmId":7,"equipmentTitle":"T102","alarmCode":"M200.1","title":"Kylvatten flöde saknas","severity":"Kritisk",
           "equipmentType":"Härdugn","areaTitle":"Härderi","count":6,"previousCount":0,"solutionCount":0,
           "firstAt":"2026-11-03T05:00:00Z","lastAt":"2026-11-28T05:00:00Z","trend":"new"}],
         "unitGroups":[{"equipmentType":"Härdugn","label":"Härdugnar","total":6,"units":[{"equipmentId":3,"title":"T102","count":6}]}],
         "missingSolution":[],"missingSolutionAlarmCount":1,"newAndRising":[]}
        """;

    [Fact]
    public async Task Asks_for_the_period_and_filters_and_reads_every_block()
    {
        var handler = new FakeHandler();
        var api = new LarmApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://larm.test/") });

        var stats = await api.GetStatisticsAsync(30, 4, 2, TestContext.Current.CancellationToken);

        Assert.Equal("api/statistics?days=30&areaId=4&equipmentTypeId=2", handler.LastRequest);
        Assert.Equal(new StatisticsTotals(12, 3, 9), stats.Current);
        Assert.True(stats.Weeks.Single().InProgress);
        var top = stats.TopAlarms.Single();
        Assert.Equal(("T102", "M200.1", StatisticsAlarm.TrendNew), (top.EquipmentTitle, top.AlarmCode, top.Trend));
        Assert.Equal("Härdugnar", stats.UnitGroups.Single().Label);
        Assert.Equal(1, stats.MissingSolutionAlarmCount);
    }

    [Fact]
    public async Task Without_filters_only_the_period_is_sent()
    {
        var handler = new FakeHandler();
        var api = new LarmApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://larm.test/") });

        await api.GetStatisticsAsync(7, null, null, TestContext.Current.CancellationToken);

        Assert.Equal("api/statistics?days=7", handler.LastRequest);
    }

    private const string UnitBody = """
        {"equipmentId":3,"title":"T102","equipmentType":"Härdugn","typeLabel":"härdugnar","areaId":1,"areaTitle":"Härderi",
         "days":90,"from":"2026-08-30T20:00:00Z","to":"2026-11-28T20:00:00Z","hasPrevious":false,"dataSince":null,
         "current":{"total":6,"highOrCritical":6,"withSolution":0},"previous":null,"weeks":[],"heatmap":[],
         "alarms":[{"alarm":{"alarmId":7,"equipmentTitle":"T102","alarmCode":"M200.1","title":"Kylvatten flöde saknas",
           "severity":"Kritisk","equipmentType":"Härdugn","areaTitle":"Härderi","count":6,"previousCount":null,"solutionCount":0,
           "firstAt":"2026-11-03T05:00:00Z","lastAt":"2026-11-28T05:00:00Z","trend":null},"lastWeeks":[0,0,0,0,0,0,0,0,0,1,2,3]}],
         "peers":[{"equipmentId":3,"title":"T102","count":6},{"equipmentId":4,"title":"T101","count":2}],
         "sameCode":{"codes":["M200.1"],"units":[{"equipmentId":4,"title":"T101","count":2},{"equipmentId":3,"title":"T102","count":6}],
           "counts":[[1,6]]}}
        """;

    [Fact]
    public async Task One_unit_is_asked_for_by_id_and_period()
    {
        var handler = new FakeHandler(UnitBody);
        var api = new LarmApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://larm.test/") });

        var unit = await api.GetUnitStatisticsAsync(3, 90, TestContext.Current.CancellationToken);

        Assert.Equal("api/statistics/equipment/3?days=90", handler.LastRequest);
        Assert.Equal(12, unit.Alarms.Single().LastWeeks.Count);
        Assert.Equal(2, unit.Peers!.Count);
        Assert.Equal([1, 6], unit.SameCode!.Counts.Single());
    }

    private sealed class FakeHandler(string body = Body) : HttpMessageHandler
    {
        public string? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request.RequestUri!.PathAndQuery.TrimStart('/');
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
