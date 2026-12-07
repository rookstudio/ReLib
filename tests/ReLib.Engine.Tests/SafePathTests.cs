using FluentAssertions;
using ReLib.Engine;

namespace ReLib.Engine.Tests;

/// <summary>Containment is the whole contract: a relative archive path may only ever resolve to a
/// location inside the trusted root, and an existing symlink must not be able to move that
/// boundary. Lexical normalization alone is not enough.</summary>
public sealed class SafePathTests
{
    private static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "relib-safepath-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Cleanup(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    [Fact]
    public void Ordinary_relative_path_is_resolved_under_the_root()
    {
        var root = TempDir();
        try
        {
            SafePath.ResolveWithinRoot(root, Path.Combine("libraries", "a.jar"))
                .Should().Be(Path.GetFullPath(Path.Combine(root, "libraries", "a.jar")));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Parent_traversal_is_rejected()
    {
        var root = TempDir();
        try
        {
            var act = () => SafePath.ResolveWithinRoot(root, Path.Combine("..", "escape.txt"));
            act.Should().Throw<InvalidOperationException>().WithMessage("*escapes extraction root*");
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Absolute_path_is_rejected()
    {
        var root = TempDir();
        try
        {
            var absolute = Path.Combine(Path.GetTempPath(), "outside.jar");
            var act = () => SafePath.ResolveWithinRoot(root, absolute);
            act.Should().Throw<InvalidOperationException>().WithMessage("*Absolute*");
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Nul_character_is_rejected()
    {
        var root = TempDir();
        try
        {
            var act = () => SafePath.ResolveWithinRoot(root, "a\0b");
            act.Should().Throw<InvalidOperationException>().WithMessage("*NUL*");
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Symlink_directory_that_points_outside_the_root_is_rejected()
    {
        if (OperatingSystem.IsWindows())
            return; // creating symlinks needs a privilege this test does not assume

        var root = TempDir();
        var outside = TempDir();
        try
        {
            if (!TryCreateDirectoryLink(Path.Combine(root, "redirect"), outside))
                return;

            var act = () => SafePath.ResolveWithinRoot(root, Path.Combine("redirect", "file.bin"));
            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*symbolic link*");
        }
        finally
        {
            Cleanup(root);
            Cleanup(outside);
        }
    }

    [Fact]
    public void Symlink_directory_that_stays_inside_the_root_is_allowed()
    {
        if (OperatingSystem.IsWindows())
            return;

        var root = TempDir();
        try
        {
            var real = Path.Combine(root, "real");
            Directory.CreateDirectory(real);
            if (!TryCreateDirectoryLink(Path.Combine(root, "alias"), real))
                return;

            SafePath.ResolveWithinRoot(root, Path.Combine("alias", "file.bin"))
                .Should().Be(Path.GetFullPath(Path.Combine(root, "alias", "file.bin")));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_root_that_is_itself_a_symlink_keeps_its_real_target_confined()
    {
        if (OperatingSystem.IsWindows())
            return;

        var parent = TempDir();
        var realRoot = Path.Combine(parent, "real");
        Directory.CreateDirectory(realRoot);
        var linkRoot = Path.Combine(parent, "link");
        try
        {
            if (!TryCreateDirectoryLink(linkRoot, realRoot))
                return;

            // The root's own link is trusted: resolving under the link stays under the real root.
            SafePath.ResolveWithinRoot(linkRoot, Path.Combine("a", "b.jar"))
                .Should().Be(Path.GetFullPath(Path.Combine(linkRoot, "a", "b.jar")));

            // A link inside that real root still cannot escape it.
            var outside = Path.Combine(parent, "outside");
            Directory.CreateDirectory(outside);
            if (!TryCreateDirectoryLink(Path.Combine(realRoot, "redirect"), outside))
                return;

            var act = () => SafePath.ResolveWithinRoot(linkRoot, Path.Combine("redirect", "x.bin"));
            act.Should().Throw<InvalidOperationException>().WithMessage("*symbolic link*");
        }
        finally
        {
            Cleanup(parent);
        }
    }

    [Fact]
    public void Dangling_symlink_is_rejected()
    {
        if (OperatingSystem.IsWindows())
            return;

        var root = TempDir();
        try
        {
            var link = Path.Combine(root, "dangling");
            // The target must be outside the root: a dangling link that points inside is odd but
            // not an escape, while one pointing outside is.
            if (!TryCreateDirectoryLink(
                    link, Path.Combine(Path.GetTempPath(), "relib-missing-" + Guid.NewGuid().ToString("N"))))
                return;

            var act = () => SafePath.ResolveWithinRoot(root, Path.Combine("dangling", "file.bin"));
            act.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static bool TryCreateDirectoryLink(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
