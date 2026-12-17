param(
    [Parameter(Mandatory = $true)][string]$PackageDirectory,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$DependencySource = 'https://api.nuget.org/v3/index.json',
    [switch]$KeepWorkspace
)

$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path $PackageDirectory).Path
$ids = @('LlrpSdk', 'LlrpSdk.Extensions.Impinj', 'LlrpSdk.Extensions.Zebra', 'LlrpDevice.Virtual.Hosting')
foreach ($id in $ids) {
    if (!(Test-Path (Join-Path $feed "$id.$Version.nupkg"))) { throw "Missing package $id.$Version.nupkg" }
}
$root = Join-Path ([IO.Path]::GetTempPath()) ('llrp-package-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
Write-Output "Consumer workspace: $root"
$enc = [Text.UTF8Encoding]::new($false)
$project = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup>'
foreach ($id in $ids) { $project += '<PackageReference Include="' + $id + '" Version="[' + [Security.SecurityElement]::Escape($Version) + ']" />' }
$project += '</ItemGroup></Project>'
[IO.File]::WriteAllText((Join-Path $root 'Consumer.csproj'), $project, $enc)
$patterns = ($ids | ForEach-Object { '<package pattern="' + $_ + '" />' }) -join ''
$config = '<configuration><packageSources><clear/><add key="candidate" value="' + [Security.SecurityElement]::Escape($feed) + '"/><add key="dependencies" value="' + [Security.SecurityElement]::Escape($DependencySource) + '"/></packageSources><packageSourceMapping><packageSource key="candidate">' + $patterns + '</packageSource><packageSource key="dependencies"><package pattern="*"/></packageSource></packageSourceMapping></configuration>'
[IO.File]::WriteAllText((Join-Path $root 'NuGet.Config'), $config, $enc)
$program = @'
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;

foreach (var version in new[] { LlrpProtocolVersion.Version101, LlrpProtocolVersion.Version11, LlrpProtocolVersion.Version20 })
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
    {
        Server = new LlrpDevice.Server.LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version },
    });
    await host.StartAsync(timeout.Token);
    await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).UseImpinj().UseZebra().Build();
    await reader.ConnectAsync(timeout.Token);
    if (reader.NegotiatedVersion != version) throw new Exception("Version mismatch");
    var settings = InventorySettings.Create(b => b.WithTid().ReportEveryTag());
    var session = await reader.StartInventoryAsync(settings, timeout.Token);
    bool received = false;
    await foreach (var tag in session.ReadReportsAsync(timeout.Token))
    {
        if (string.IsNullOrEmpty(tag.EpcHex)) throw new Exception("No EPC");
        Console.WriteLine($"{version}: {tag.EpcHex}");
        received = true;
        break;
    }
    if (!received) throw new Exception("Report stream ended without EPC");
    await reader.ClearInventorySettingsAsync(timeout.Token);
    var resources = await reader.ObserveResourcesAsync(timeout.Token);
    if (resources.RoSpecs.Count != 0 || resources.AccessSpecs.Count != 0) throw new Exception("Residual resources");
}
Console.WriteLine("PACKAGE_CONSUMER_OK");
'@
[IO.File]::WriteAllText((Join-Path $root 'Program.cs'), $program, $enc)
$succeeded = $false
Push-Location $root
try {
    dotnet restore --configfile NuGet.Config --packages (Join-Path $root 'packages') --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "Consumer restore failed: $LASTEXITCODE" }
    dotnet run -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Consumer execution failed: $LASTEXITCODE" }
    $succeeded = $true
}
finally {
    Pop-Location
    if ($succeeded -and -not $KeepWorkspace) {
        $resolvedRoot = [IO.Path]::GetFullPath($root)
        $tempRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
        $leaf = Split-Path $resolvedRoot -Leaf
        if (-not $resolvedRoot.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
            $leaf -notmatch '^llrp-package-smoke-[0-9a-f]{32}$') {
            Write-Warning "Refusing to remove unexpected workspace path: $resolvedRoot"
        } else {
            try {
                Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
                Write-Output "Consumer workspace removed: $resolvedRoot"
            } catch {
                Write-Warning "Could not remove consumer workspace $resolvedRoot`: $($_.Exception.Message)"
            }
        }
    } else {
        Write-Output "Consumer workspace retained: $root"
    }
}
