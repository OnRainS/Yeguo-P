$ErrorActionPreference = 'Stop'
$source = (Resolve-Path (Join-Path $PSScriptRoot '../Features/Resources/ResourceRetryPolicy.cs')).Path
$escaped = [Security.SecurityElement]::Escape($source)
$temp = Join-Path ([IO.Path]::GetTempPath()) ('YeGuoRetrySmoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><Compile Include="$escaped" Link="Policy.cs"/></ItemGroup>
</Project>
"@ | Set-Content -Encoding UTF8 (Join-Path $temp 'Smoke.csproj')
    @'
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using YeGuo.UI.Prototype;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
foreach (int status in new[] { 401,403,404,423,400 })
    Check(!ResourceRetryPolicy.Classify(new HttpRequestException("test", null, (HttpStatusCode)status)).Retryable, "no retry " + status);
foreach (int status in new[] { 408,429,500,502,503,504 })
    Check(ResourceRetryPolicy.Classify(new HttpRequestException("test", null, (HttpStatusCode)status)).Retryable, "retry " + status);
Check(ResourceRetryPolicy.Classify(new TimeoutException()).Retryable, "timeout");
Check(ResourceRetryPolicy.Classify(new HttpRequestException()).Retryable, "transport");
Check(!ResourceRetryPolicy.Classify(new IOException()).Retryable, "local IO");
Check(ResourceRetryPolicy.Classify(new ResourceIntegrityException("digest mismatch")).Retryable, "resource integrity mismatch");
Check(!ResourceRetryPolicy.Classify(new InvalidDataException()).Retryable, "invalid package data");
Check(ResourceRetryPolicy.MaxRetryRounds == 3, "three automatic retry rounds");
for (int i=0;i<20;i++)
{
    var first=ResourceRetryPolicy.DelayForRound(1).TotalSeconds;
    var second=ResourceRetryPolicy.DelayForRound(2).TotalSeconds;
    var third=ResourceRetryPolicy.DelayForRound(3).TotalSeconds;
    if (first < 10 || first > 20 || second < 20 || second > 40 || third < 40 || third > 60)
        throw new Exception("jitter bounds");
}
Check(true, "jitter bounds");
var limiter = new AdaptiveDownloadLimiter(8,24);
Check(limiter.CurrentTarget == 8 && AdaptiveDownloadLimiter.PacingIntervalMs(8) == 24, "initial concurrency and pacing");
foreach (int target in new[] { 12,18,24 })
{
    for (int i = 0; i < 24; i++) limiter.ReportSuccess();
    Check(limiter.CurrentTarget == target, "fast startup ramp " + target);
}
for (int i = 0; i < 32 * 20; i++) limiter.ReportSuccess();
Check(limiter.CurrentTarget == 24 && AdaptiveDownloadLimiter.PacingIntervalMs(24) == 8, "ramp to 24, approximately 125 theoretical starts/sec (OS timer-limited)");
var integrityCongestion = new AdaptiveDownloadLimiter(12,12);
integrityCongestion.ReportFailure(new ResourceIntegrityException("digest mismatch"));
Check(integrityCongestion.CurrentTarget == 11, "integrity mismatch reduces concurrency");
var congestion = new AdaptiveDownloadLimiter(24,24);
for (int i = 0; i < 3; i++) congestion.ReportFailure(new TimeoutException());
Check(congestion.CurrentTarget == 11, "repeated timeout fast reduction");
congestion.ReportThrottle(TimeSpan.FromSeconds(2));
Check(congestion.CurrentTarget == 5, "server throttle halves window");
for (int i = 0; i < 64; i++) congestion.ReportSuccess();
Check(congestion.CurrentTarget == 5, "old successes during cooldown cannot raise window");
var recovery = new AdaptiveDownloadLimiter(24,24);
recovery.ReportFailure(new TimeoutException());
for (int i = 0; i < 31; i++) recovery.ReportSuccess();
Check(recovery.CurrentTarget == 23, "recovery waits for stable successes");
recovery.ReportSuccess();
Check(recovery.CurrentTarget == 24, "recovery capped at maximum");

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var clock = Stopwatch.StartNew();
var ticks = await Task.WhenAll(Enumerable.Range(0,41).Select(async _ =>
{
    using var lease=await limiter.EnterAsync(deadline.Token);
    return clock.Elapsed.TotalMilliseconds;
}));
Array.Sort(ticks);
Check(ticks[^1] - ticks[0] >= 300 && ticks[^1] - ticks[0] < 5000, "41 admissions paced without bursting");
Console.WriteLine($"Synthetic admission rate: {40_000 / (ticks[^1]-ticks[0]):F1}/s");
limiter.ReportThrottle(TimeSpan.FromSeconds(2));
Check(limiter.CurrentTarget == 12, "429/503 reduces maximum window by half");
using (var stop = new CancellationTokenSource(500))
{
    try { using var lease = await limiter.EnterAsync(stop.Token); throw new Exception("Retry-After ignored"); }
    catch (OperationCanceledException) { Check(true,"cooldown and cancellation"); }
}
var priorityLimiter = new AdaptiveDownloadLimiter(1,1);
var occupied = await priorityLimiter.EnterAsync(deadline.Token);
var bulk = priorityLimiter.EnterAsync(deadline.Token);
var priority = priorityLimiter.EnterAsync(deadline.Token,true);
occupied.Dispose();
Check(await Task.WhenAny(bulk,priority) == priority,"foreground priority");
(await priority).Dispose();
(await bulk).Dispose();
'@ | Set-Content -Encoding UTF8 (Join-Path $temp 'Program.cs')
    & dotnet run --project (Join-Path $temp 'Smoke.csproj') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Resource retry smoke failed' }
} finally { Remove-Item -LiteralPath $temp -Recurse -Force }
