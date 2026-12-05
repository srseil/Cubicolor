using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Cubicolor.Platform;
using Cubicolor.Platform.Linux;
using Cubicolor.Platform.Vulkan;
using Cubicolor.Render;
using Cubicolor.Simulation.Input;
using Cubicolor.Utilities;
using Xunit;

namespace Cubicolor.Tests;

// The Linux platform pieces that can be checked without a window or a controller.
public sealed class LinuxPlatformTests
{
    [Fact]
    public void FreeType_reads_metrics_glyphs_kerning_and_coverage()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        using var font = new FreeTypeFont(Repo.Assets(Path.Combine("fonts", "Vollkorn-Regular.ttf")), 48);

        Assert.InRange(font.Ascent, 30, 60);
        Assert.InRange(font.Descent, 5, 25);
        ushort a = font.GlyphFor('A');
        Assert.NotEqual(0, a);
        Assert.Equal(0, font.GlyphFor(''));   // a private-use character Vollkorn hasn't
        Assert.InRange(font.Advance(a), 20, 48);
        // The font's own kerning, from its GPOS table through HarfBuzz: A and V close up.
        Assert.True(font.Kerning('A', 'V') < -0.5f, $"A-V kerning {font.Kerning('A', 'V')}");
        Assert.Equal(0, font.Kerning('n', 'n'), 0.01f);

        GlyphInk? ink = font.Rasterize(a);
        Assert.NotNull(ink);
        Assert.InRange(ink.Height, 25, 48);
        // Its top sits about a cap height above the baseline, its foot on it.
        Assert.InRange(ink.Top, 25, 40);
        Assert.InRange(ink.Top - ink.Height, -2, 2);
        Assert.Contains(ink.Coverage, c => c == 255);
        Assert.Contains(ink.Coverage, c => c is > 0 and < 255);   // antialiased
        Assert.Null(font.Rasterize(font.GlyphFor(' ')));
    }

    // The structures as vulkan_core.h lays them out on 64-bit Linux (sizeof, read off the header by a C program).
    [Fact]
    public void Vulkan_structures_have_the_headers_sizes()
    {
        Assert.Equal(48, Unsafe.SizeOf<Vk.ApplicationInfo>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.InstanceCreateInfo>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.DeviceQueueCreateInfo>());
        Assert.Equal(72, Unsafe.SizeOf<Vk.DeviceCreateInfo>());
        Assert.Equal(80, Unsafe.SizeOf<Vk.PhysicalDeviceVulkan13Features>());
        Assert.Equal(240, Unsafe.SizeOf<Vk.PhysicalDeviceFeatures2>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.QueueFamilyProperties>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.MemoryRequirements>());
        Assert.Equal(56, Unsafe.SizeOf<Vk.BufferCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.MemoryAllocateInfo>());
        Assert.Equal(88, Unsafe.SizeOf<Vk.ImageCreateInfo>());
        Assert.Equal(80, Unsafe.SizeOf<Vk.ImageViewCreateInfo>());
        Assert.Equal(80, Unsafe.SizeOf<Vk.SamplerCreateInfo>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.ShaderModuleCreateInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.DescriptorSetLayoutBinding>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.DescriptorSetLayoutCreateInfo>());
        Assert.Equal(12, Unsafe.SizeOf<Vk.PushConstantRange>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.PipelineLayoutCreateInfo>());
        Assert.Equal(8, Unsafe.SizeOf<Vk.DescriptorPoolSize>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.DescriptorPoolCreateInfo>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.DescriptorSetAllocateInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.DescriptorBufferInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.DescriptorImageInfo>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.WriteDescriptorSet>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.PipelineShaderStageCreateInfo>());
        Assert.Equal(12, Unsafe.SizeOf<Vk.VertexInputBindingDescription>());
        Assert.Equal(16, Unsafe.SizeOf<Vk.VertexInputAttributeDescription>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.PipelineVertexInputStateCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.PipelineInputAssemblyStateCreateInfo>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.PipelineViewportStateCreateInfo>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.PipelineRasterizationStateCreateInfo>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.PipelineMultisampleStateCreateInfo>());
        Assert.Equal(28, Unsafe.SizeOf<Vk.StencilOpState>());
        Assert.Equal(104, Unsafe.SizeOf<Vk.PipelineDepthStencilStateCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.PipelineColorBlendAttachmentState>());
        Assert.Equal(56, Unsafe.SizeOf<Vk.PipelineColorBlendStateCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.PipelineDynamicStateCreateInfo>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.PipelineRenderingCreateInfo>());
        Assert.Equal(144, Unsafe.SizeOf<Vk.GraphicsPipelineCreateInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.CommandPoolCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.CommandBufferAllocateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.CommandBufferBeginInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.FlagsCreateInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.QueryPoolCreateInfo>());
        Assert.Equal(96, Unsafe.SizeOf<Vk.ImageMemoryBarrier2>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.DependencyInfo>());
        Assert.Equal(16, Unsafe.SizeOf<Vk.ClearValue>());
        Assert.Equal(72, Unsafe.SizeOf<Vk.RenderingAttachmentInfo>());
        Assert.Equal(72, Unsafe.SizeOf<Vk.RenderingInfo>());
        Assert.Equal(24, Unsafe.SizeOf<Vk.Viewport>());
        Assert.Equal(16, Unsafe.SizeOf<Vk.Rect2D>());
        Assert.Equal(56, Unsafe.SizeOf<Vk.BufferImageCopy>());
        Assert.Equal(68, Unsafe.SizeOf<Vk.ImageCopy>());
        Assert.Equal(80, Unsafe.SizeOf<Vk.ImageBlit>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.SubmitInfo2>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.SemaphoreSubmitInfo>());
        Assert.Equal(32, Unsafe.SizeOf<Vk.CommandBufferSubmitInfo>());
        Assert.Equal(40, Unsafe.SizeOf<Vk.XlibSurfaceCreateInfo>());
        Assert.Equal(52, Unsafe.SizeOf<Vk.SurfaceCapabilities>());
        Assert.Equal(8, Unsafe.SizeOf<Vk.SurfaceFormat>());
        Assert.Equal(104, Unsafe.SizeOf<Vk.SwapchainCreateInfo>());
        Assert.Equal(64, Unsafe.SizeOf<Vk.PresentInfo>());
        Assert.Equal(48, Unsafe.SizeOf<Vk.DebugUtilsMessengerCreateInfo>());
    }

    [Fact]
    public void Vulkan_draws_a_frame_offscreen_and_reads_it_back()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        using var renderer = new VulkanRenderer(IntPtr.Zero, 0, () => (64, 32), vsync: false);
        var mesh = renderer.Upload(RoundedBox.Build(new Vector3(1), 0.1f, 4));
        var scene = new Scene
        {
            Background = new Vector4(1, 0, 0, 1),
            Projection = Matrix4x4.CreateOrthographic(4, 2, -10, 10),
            Lighting = new Lighting(Vector3.UnitY, new Vector3(1), Vector3.Zero, 0, 1),
        };
        // Up in the scene is up in the picture: a box above the middle, none below it.
        scene.Items.Add(new DrawItem(mesh, Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateTranslation(0, 0.5f, 0), new Vector4(0, 0, 1, 1)));

        Assert.True(renderer.Draw(scene, [], []));
        byte[] pixels = renderer.ReadPixels();

        Assert.Equal(64 * 32 * 4, pixels.Length);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[..4]);                           // the background in a corner
        int above = (8 * 64 + 32) * 4, below = (24 * 64 + 32) * 4;
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[above..(above + 4)]);            // the box, lit by the ambient alone
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[below..(below + 4)]);
        Assert.Equal(64, renderer.Width);

        // The overlay: a solid triangle over the top left, in pixels from there, sampling the atlas's covered corner
        // (uploaded here as OverlayAtlas does).
        _ = new OverlayAtlas(renderer.Atlas);
        var white = new Vector4(1, 1, 1, 1);
        Assert.True(renderer.Draw(scene, [], [new(new(0, 0), new(0.0001f), white), new(new(16, 0), new(0.0001f), white), new(new(0, 16), new(0.0001f), white)]));
        pixels = renderer.ReadPixels();
        int corner = (2 * 64 + 2) * 4;
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixels[corner..(corner + 4)]);
    }

    // The swap chain's path (create, resize, copy, present, show again) on a window that is never mapped, so nothing shows.
    [Fact]
    public void Vulkan_presents_to_a_window()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("DISPLAY") != null, "Linux with an X11 display only");
        using var window = new X11Window(200, 100, "Cubicolor test", null, show: false);
        (int Width, int Height) size = (120, 80);
        using (var renderer = new VulkanRenderer(window.Display, window.Handle, () => size, vsync: false))
        {
            var scene = new Scene { Background = new Vector4(0, 1, 0, 1) };
            Assert.False(renderer.ShowAgain());
            Assert.True(renderer.Draw(scene, [], []));
            size = (90, 60);
            Assert.True(renderer.Draw(scene, [], []));
            // Larger than the window, as X11's size is for a moment while the window is made smaller: the swap chain
            // takes the surface's size, and the frame is copied into no more than that.
            size = (300, 150);
            Assert.True(renderer.Draw(scene, [], []));
            Assert.True(renderer.Draw(scene, [], []));
            size = (90, 60);
            Assert.True(renderer.Draw(scene, [], []));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, renderer.ReadPixels()[..4]);
            Assert.True(renderer.ShowAgain());
            Assert.True(renderer.ShowAgain());
        }
        using (var renderer = new VulkanRenderer(window.Display, window.Handle, () => size, vsync: true))
            Assert.True(renderer.Draw(new Scene(), [], []));
    }

    [Fact]
    public void Every_controller_and_arrow_key_symbol_draws_from_PromptFont_at_the_size_asked()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        string fonts = Repo.Assets("fonts");
        var names = new List<string>();
        foreach (PadFamily family in Enum.GetValues<PadFamily>())
            foreach (GamepadButtons button in new[] { GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North,
                         GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder, GamepadButtons.Menu, GamepadButtons.Options,
                         GamepadButtons.Up, GamepadButtons.Down, GamepadButtons.Left, GamepadButtons.Right })
            {
                IReadOnlyList<string> symbols = PromptSymbols.For(button, family);
                Assert.Single(symbols);
                names.Add(symbols[0]);
            }
        foreach (Key key in new[] { Key.Up, Key.Down, Key.Left, Key.Right }) names.Add(PromptSymbols.For(key)!);
        Assert.Null(PromptSymbols.For(Key.Escape));

        foreach (string name in names.Distinct())
        {
            GlyphInk? ink = PromptSymbols.Rasterize(fonts, name, 24);
            Assert.True(ink != null, name);
            Assert.InRange(ink.Height, name.StartsWith("icon-arrow-") ? 16 : 22, name.StartsWith("icon-arrow-") ? 20 : 26);
        }
        Assert.Null(PromptSymbols.Rasterize(fonts, "no-such-symbol", 24));
    }

    [Fact]
    public void Every_key_with_an_evdev_code_maps_back_to_itself()
    {
        foreach (Key key in Enum.GetValues<Key>())
            if (LinuxKeys.ToKeycode(key) is int keycode)
                Assert.Equal(key, LinuxKeys.FromKeycode(keycode));
        Assert.Equal(Key.Up, LinuxKeys.FromKeycode(103 + 8));
        Assert.Equal(Key.A, LinuxKeys.FromKeycode(30 + 8));
        Assert.Equal(Key.Unknown, LinuxKeys.FromKeycode(3));
        Assert.Equal("Up", LinuxKeys.Name(Key.Up));
    }

    [Fact]
    public void The_languages_come_from_language_then_the_locale()
    {
        string[] Of(params (string Name, string Value)[] env) =>
            LinuxDesktop.PreferredLanguages(name => Array.Find(env, e => e.Name == name).Value);

        Assert.Equal(["de_DE", "en_US"], Of(("LANGUAGE", "de_DE:en_US"), ("LANG", "en_US.UTF-8")));
        Assert.Equal(["fr_FR"], Of(("LC_ALL", "fr_FR.UTF-8@euro"), ("LANG", "de_DE.UTF-8")));
        Assert.Equal(["pt_BR"], Of(("LC_MESSAGES", "pt_BR.UTF-8"), ("LANG", "C")));
        Assert.Empty(Of(("LANGUAGE", "de"), ("LANG", "C")));
        Assert.Empty(Of());
    }

    [Fact]
    public void A_png_reads_back_what_was_written()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cubicolor-{Guid.NewGuid():N}.png");
        var pixels = new byte[5 * 3 * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte) (i * 7);
        try
        {
            Png.Write(path, pixels, 5, 3, bgra: false);
            var (read, width, height) = Png.Read(path);
            Assert.Equal((5, 3), (width, height));
            Assert.Equal(pixels, read);
            // The game's icon, which the window shows.
            var (icon, iconWidth, _) = Png.Read(Repo.Assets("icon.png"));
            Assert.Equal(iconWidth * iconWidth * 4, icon.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Plays (silence: the mixer has nothing to play) through the default device, when there is one.
    [Fact]
    public void ALSA_takes_sound_from_the_mixer()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        var mixer = new Audio.Mixer();
        using AlsaOutput? output = AlsaOutput.Start(mixer);
        Assert.SkipWhen(output == null, "No sound device");
        System.Threading.Thread.Sleep(200);
        output.Watch();
    }

    [Fact]
    public void Steam_inputs_stand_ins_are_parsed()
    {
        Assert.Equal([(0x045e, 0x028e), (0x054c, 0x0ce6)], EvdevPads.IgnoredDevices("0x045e/0x028e, 0x054c/0x0CE6,junk"));
        Assert.Empty(EvdevPads.IgnoredDevices(null));
    }

    // Looks at every input device there is, reading none as a pad that isn't one.
    [Fact]
    public void Evdev_reads_whatever_pads_there_are()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        using var pads = new EvdevPads();
        GamepadState state = pads.Read();
        Assert.Equal(GamepadButtons.None, state.Pressed);
    }
}
