using System;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using Cubicolor.Platform.Linux;
using Cubicolor.Platform.Vulkan;
using Cubicolor.Render;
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
}
