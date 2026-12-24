using System.Runtime.Intrinsics.X86;
using System.Text.RegularExpressions;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class StartupRequirementsTests
{
    [Fact]
    public void CheckCpuSupportReturnsSupportedWhenAvx2IsAvailable()
    {
        CpuRequirementCheckResult result = StartupRequirements.CheckCpuSupport(isAvx2Supported: true);

        Assert.True(result.IsSupported);
        Assert.Null(result.ErrorTitle);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void CheckCpuSupportReturnsActionableErrorWhenAvx2IsMissing()
    {
        CpuRequirementCheckResult result = StartupRequirements.CheckCpuSupport(isAvx2Supported: false);

        Assert.False(result.IsSupported);
        Assert.NotEqual(0, StartupRequirements.UnsupportedCpuExitCode);
        Assert.Equal(StartupRequirements.UnsupportedCpuTitle, result.ErrorTitle);
        Assert.Equal(StartupRequirements.UnsupportedCpuMessage, result.ErrorMessage);
        Assert.Contains("AVX2", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("64-bit", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("Intel 4th Gen", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("AMD", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("Ryzen", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("x86_64-v3", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckHostCpuMatchesRuntimeAvx2Support()
    {
        CpuRequirementCheckResult result = StartupRequirements.CheckHostCpu();

        Assert.Equal(Avx2.IsSupported, result.IsSupported);
        if (Avx2.IsSupported)
        {
            Assert.Null(result.ErrorTitle);
            Assert.Null(result.ErrorMessage);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorTitle));
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }
    }

    [Fact]
    public void ReleaseWorkflowPinsLibMpvX8664V3AssetAndSha256()
    {
        string repoRoot = FindRepoRoot();
        string workflowPath = Path.Combine(repoRoot, ".github", "workflows", "release.yml");
        string yaml = File.ReadAllText(workflowPath);

        Assert.Matches(
            new Regex(@"LIBMPV_URL:\s*'https://github\.com/shinchiro/mpv-winbuild-cmake/releases/download/\d+/mpv-dev-x86_64-v3-[^']+\.7z'"),
            yaml);
        Assert.Matches(
            new Regex(@"LIBMPV_SHA256:\s*'[0-9a-f]{64}'"),
            yaml);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate AvioX.sln above test output directory.");
    }
}
