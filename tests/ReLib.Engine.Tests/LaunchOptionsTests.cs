using FluentAssertions;
using ReLib.Engine.Abstractions.Launch;

namespace ReLib.Engine.Tests;

/// <summary>The pure translation from per-launch knobs to JVM and game arguments. It is the one
/// place the memory and window/server settings become arguments, so a caller assembling its own
/// context applies exactly what the context builder would.</summary>
public class LaunchOptionsTests
{
    [Fact]
    public void Empty_options_contribute_no_arguments()
    {
        var options = new LaunchOptions();

        options.ToJvmArguments().Should().BeEmpty();
        options.ToGameArguments().Should().BeEmpty();
    }

    [Fact]
    public void Memory_becomes_heap_bounds_in_profile_order()
    {
        var options = new LaunchOptions { MaxMemory = "4G", InitialMemory = "512M" };

        options.ToJvmArguments().Should().Equal("-Xmx4G", "-Xms512M");
    }

    [Fact]
    public void Each_flag_and_value_is_a_separate_element()
    {
        // A launcher passes every element as one argument, so a bundled "--width 1280" would reach
        // the game as one unrecognized token.
        var options = new LaunchOptions { WindowWidth = 1280, WindowHeight = 720 };

        options.ToGameArguments().Should().Equal("--width", "1280", "--height", "720");
    }

    [Fact]
    public void Fullscreen_is_a_lone_flag_only_when_set()
    {
        new LaunchOptions { Fullscreen = true }.ToGameArguments().Should().Equal("--fullscreen");
        new LaunchOptions { Fullscreen = false }.ToGameArguments().Should().BeEmpty();
    }

    [Fact]
    public void Port_is_emitted_only_alongside_a_server()
    {
        new LaunchOptions { ServerAddress = "mc.example.com", ServerPort = 25566 }
            .ToGameArguments().Should().Equal("--server", "mc.example.com", "--port", "25566");

        // A port with no address is the game's own no-op: --port means nothing without --server.
        new LaunchOptions { ServerPort = 25566 }.ToGameArguments().Should().BeEmpty();

        // A server with no port omits --port and lets the game default it.
        new LaunchOptions { ServerAddress = "mc.example.com" }
            .ToGameArguments().Should().Equal("--server", "mc.example.com");
    }

    [Fact]
    public void QuickPlay_emits_one_address_instead_of_the_legacy_pair()
    {
        // 1.20 removed --server/--port; the modern client reads one host[:port] argument. The
        // legacy pair stays the default, so only an explicit QuickPlayServer switches the shape.
        var options = new LaunchOptions
        {
            ServerAddress = "mc.example.com",
            ServerPort = 25566,
            QuickPlayServer = true,
        };

        options.ToGameArguments().Should().Equal(
            "--quickPlayMultiplayer", "mc.example.com:25566");
    }

    [Fact]
    public void QuickPlay_without_a_port_emits_the_host_alone()
    {
        new LaunchOptions { ServerAddress = "mc.example.com", QuickPlayServer = true }
            .ToGameArguments().Should().Equal("--quickPlayMultiplayer", "mc.example.com");
    }

    [Fact]
    public void QuickPlay_wraps_an_unbracketed_ipv6_literal()
    {
        // A literal's own colons must not be mistaken for the host/port separator.
        new LaunchOptions
        {
            ServerAddress = "::1",
            ServerPort = 25566,
            QuickPlayServer = true,
        }.ToGameArguments().Should().Equal("--quickPlayMultiplayer", "[::1]:25566");

        new LaunchOptions { ServerAddress = "[::1]", QuickPlayServer = true }
            .ToGameArguments().Should().Equal("--quickPlayMultiplayer", "[::1]");
    }

    [Fact]
    public void QuickPlay_with_no_server_still_emits_nothing()
    {
        new LaunchOptions { QuickPlayServer = true, ServerPort = 25566 }
            .ToGameArguments().Should().BeEmpty();
    }
}
