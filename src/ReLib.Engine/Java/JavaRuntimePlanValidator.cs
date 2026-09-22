using System.Globalization;
using ReLib.Engine.Abstractions.Java;

namespace ReLib.Engine.Java;

/// <summary>Validates provider metadata before it crosses the pure planning boundary.</summary>
internal static class JavaRuntimePlanValidator
{
    public static JavaRuntimeArtifact CreateMojangArtifact(JavaFileEntry file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return ValidateArtifact(new JavaRuntimeArtifact
        {
            Url = file.Url,
            DigestAlgorithm = JavaRuntimeDigestAlgorithm.Sha1,
            Digest = file.Sha1 ?? "",
            Size = file.Size,
            RelativePath = file.Name,
            Executable = file.Executable,
            UnixMode = file.Executable ? 0x1ED : null,
        });
    }

    public static JavaRuntimePlan Validate(JavaRuntimePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.RuntimeId);
        if (plan.MajorVersion <= 0)
            throw new InvalidDataException("A managed Java plan must declare a positive major version.");
        if (plan.Artifacts.Count == 0)
            throw new InvalidDataException("A managed Java plan must contain at least one artifact.");

        foreach (var artifact in plan.Artifacts)
            ValidateArtifact(artifact);

        ValidateRelativePath(plan.ExecutablePath);
        if (plan.ExecutableMode is < 0 or > 0x1FF)
            throw new InvalidDataException("The Java executable mode must fit Unix permission bits.");
        if (plan.Recipe.StripLeadingPathComponents < 0)
            throw new InvalidDataException("A Java tree recipe cannot strip a negative path count.");

        return plan;
    }

    public static JavaRuntimeArtifact ValidateArtifact(JavaRuntimeArtifact artifact)
    {
        if (!Uri.TryCreate(artifact.Url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidDataException($"Invalid managed Java artifact URL: '{artifact.Url}'.");
        }

        ValidateRelativePath(artifact.RelativePath);
        if (artifact.Size <= 0)
            throw new InvalidDataException(
                $"Managed Java artifact '{artifact.RelativePath}' has no exact positive size.");

        var expectedLength = artifact.DigestAlgorithm switch
        {
            JavaRuntimeDigestAlgorithm.Sha1 => 40,
            JavaRuntimeDigestAlgorithm.Sha256 => 64,
            _ => throw new InvalidDataException("Unsupported managed Java digest algorithm."),
        };
        if (artifact.Digest.Length != expectedLength
            || !artifact.Digest.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException(
                $"Managed Java artifact '{artifact.RelativePath}' has an invalid "
                + $"{artifact.DigestAlgorithm.ToString().ToUpper(CultureInfo.InvariantCulture)} digest.");
        }

        return artifact with { Digest = artifact.Digest.ToLowerInvariant() };
    }

    private static void ValidateRelativePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/');
        if (normalized[0] == '/'
            || normalized.Split('/').Any(part => part is "" or "." or "..")
            || (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':'))
        {
            throw new InvalidDataException($"Managed Java path is not confined: '{path}'.");
        }
    }
}
