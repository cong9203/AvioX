using System.Runtime.Intrinsics.X86;

namespace AvioX.Core.Models;

public readonly record struct CpuRequirementCheckResult(
    bool IsSupported,
    string? ErrorTitle,
    string? ErrorMessage);

public static class StartupRequirements
{
    public const int UnsupportedCpuExitCode = 1;

    public const string UnsupportedCpuTitle = "AvioX — Unsupported Processor";

    public const string UnsupportedCpuMessage =
        "AvioX requires a 64-bit CPU with AVX2 support (Intel 4th Gen Haswell / AMD Excavator or Ryzen, or newer).\n\n" +
        "This processor does not support AVX2 instructions required by AvioX's bundled media engine (libmpv x86_64-v3), so AvioX cannot start.";

    public static CpuRequirementCheckResult CheckHostCpu()
    {
        return CheckCpuSupport(Avx2.IsSupported);
    }

    public static CpuRequirementCheckResult CheckCpuSupport(bool isAvx2Supported)
    {
        if (isAvx2Supported)
        {
            return new CpuRequirementCheckResult(true, null, null);
        }

        return new CpuRequirementCheckResult(
            false,
            UnsupportedCpuTitle,
            UnsupportedCpuMessage);
    }
}
