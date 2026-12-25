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
        return CheckCpuSupport(Avx2.IsSupported || IsCpuIdAvx2Supported());
    }

    public static bool IsCpuIdAvx2Supported()
    {
        if (!X86Base.IsSupported)
        {
            return false;
        }

        (int maxLeaf, _, _, _) = X86Base.CpuId(0, 0);
        if (maxLeaf < 7)
        {
            return false;
        }

        (_, _, int leaf1Ecx, _) = X86Base.CpuId(1, 0);
        (_, int leaf7Ebx, _, _) = X86Base.CpuId(7, 0);
        return EvaluateCpuIdAvx2(maxLeaf, leaf1Ecx, leaf7Ebx);
    }

    public static bool EvaluateCpuIdAvx2(int maxLeaf, int leaf1Ecx, int leaf7Ebx)
    {
        if (maxLeaf < 7)
        {
            return false;
        }

        const int OsXSaveBit = 1 << 27;
        const int AvxBit = 1 << 28;
        if ((leaf1Ecx & (OsXSaveBit | AvxBit)) != (OsXSaveBit | AvxBit))
        {
            return false;
        }

        const int Avx2Bit = 1 << 5;
        return (leaf7Ebx & Avx2Bit) != 0;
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
