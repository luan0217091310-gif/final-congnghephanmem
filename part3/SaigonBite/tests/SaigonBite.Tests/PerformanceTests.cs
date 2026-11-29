using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using SaigonBite.Core.Pricing;
using Xunit.Abstractions;
using static SaigonBite.Tests.Fx;

namespace SaigonBite.Tests;

/// <summary>NFR1: price calculation completes in under 1.5 seconds for an order of up to 30 lines (30 runs each for 1, 15 and 30 lines).
/// The environment, assembly version and every run's time are written to the test output, which the TRX file keeps (P1-59).</summary>
public class PerformanceTests(ITestOutputHelper output)
{
    [Theory(DisplayName = "NFR1 pricing completes in < 1.5 s (30 runs per size)")]
    [InlineData("T-92", 1)]
    [InlineData("T-92", 15)]
    [InlineData("T-92", 30)]
    public void Nfr1_Pricing_Under_1500ms(string id, int lines)
    {
        var engine = new PricingEngine();
        var request = ReqLines(lines, 60_000);       // S >= 50,000 even with a single line (BR1)
        engine.Price(request);                       // warm-up (JIT) is not part of the measured runs

        var runs = new List<double>(30);
        for (var run = 0; run < 30; run++)
        {
            var sw = Stopwatch.StartNew();
            var outcome = engine.Price(request);
            sw.Stop();
            Assert.True(outcome.IsAccepted);
            runs.Add(sw.Elapsed.TotalMilliseconds);
        }

        var version = typeof(PricingEngine).Assembly.GetName().Version;
        output.WriteLine($"{id} NFR1 {lines} line(s); {RuntimeInformation.OSDescription}; {RuntimeInformation.FrameworkDescription}; " +
                         $"{RuntimeInformation.ProcessArchitecture}; {Environment.ProcessorCount} logical CPUs; SaigonBite.Core {version}; " +
                         $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        output.WriteLine("Run times (ms): " + string.Join("; ", runs.Select((ms, i) =>
            $"{i + 1}={ms.ToString("0.0000", CultureInfo.InvariantCulture)}")));
        output.WriteLine($"Slowest {runs.Max().ToString("0.0000", CultureInfo.InvariantCulture)} ms, " +
                         $"mean {runs.Average().ToString("0.0000", CultureInfo.InvariantCulture)} ms, limit 1500 ms");
        Assert.Equal(30, runs.Count);
        Assert.All(runs, ms => Assert.True(ms < 1500, $"A run took {ms:N2} ms for {lines} line(s)."));
    }
}
