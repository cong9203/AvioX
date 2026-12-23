namespace AvioX.Core.Models;

public static class RenderingBackendResolver
{
    private const string BackendArgPrefix = "--backend=";

    public static RenderingBackend Resolve(IReadOnlyList<string>? args, RenderingBackend configuredBackend)
    {
        if (args is not null)
        {
            for (int i = 0; i < args.Count; i++)
            {
                string? arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                {
                    continue;
                }

                string trimmedArg = arg.Trim();
                if (!trimmedArg.StartsWith(BackendArgPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string value = trimmedArg[BackendArgPrefix.Length..].Trim();
                if (TryParseCliValue(value, out RenderingBackend parsed))
                {
                    return parsed;
                }
            }
        }

        return Enum.IsDefined(configuredBackend)
            ? configuredBackend
            : RenderingBackend.D3D11;
    }

    public static bool TryParseCliValue(string? value, out RenderingBackend backend)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            backend = default;
            return false;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, "d3d11", StringComparison.OrdinalIgnoreCase))
        {
            backend = RenderingBackend.D3D11;
            return true;
        }

        if (string.Equals(trimmed, "angle", StringComparison.OrdinalIgnoreCase))
        {
            backend = RenderingBackend.Angle;
            return true;
        }

        if (string.Equals(trimmed, "wgl", StringComparison.OrdinalIgnoreCase))
        {
            backend = RenderingBackend.Wgl;
            return true;
        }

        backend = default;
        return false;
    }

    public static string ToDisplayLabel(RenderingBackend backend)
    {
        return backend switch
        {
            RenderingBackend.D3D11 => "D3D11",
            RenderingBackend.Angle => "ANGLE",
            RenderingBackend.Wgl => "WGL",
            _ => "D3D11"
        };
    }
}
