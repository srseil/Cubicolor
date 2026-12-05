using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Cubicolor.Render;
using Cubicolor.Utilities;
using static Cubicolor.Platform.Vulkan.Vk;

namespace Cubicolor.Platform.Vulkan;

// The renderer on Linux. One pass a frame into a multisampled sRGB target: the underlay, the scene's opaque meshes,
// then its translucent ones farthest first, then the overlay; resolved into a single-sampled sRGB image, which is
// copied into the window's swap chain or, with no window (headless), read back by ReadPixels. Vulkan 1.3: dynamic
// rendering (no render pass objects) and synchronization2.
//
// The shaders are GLSL compiled to SPIR-V at build time (Cubicolor.csproj) and embedded. Vulkan's clip space has y
// down where Metal's and Direct3D's have it up; the viewport is flipped (a negative height), so the same matrices and
// the same overlay arithmetic draw the same picture.
internal sealed unsafe class VulkanRenderer : IRenderer
{
    private const int Samples = 4;
    private const int ColorFormat = FormatB8G8R8A8Srgb;
    private const int DepthFormat = FormatD32Sfloat;
    private const int FramesInFlight = 2;
    private const int BindGraphics = 0;

    private readonly Func<(int Width, int Height)> _size;
    private readonly bool _vsync;
    private readonly IntPtr _instance, _physical, _device, _queue;
    private readonly uint _queueFamily;
    private readonly string _deviceName;
    private readonly ulong _messenger;
    private readonly uint[] _memoryTypes;   // each type's property flags
    private readonly float _timestampPeriod;   // nanoseconds a tick, 0 without timestamps

    private readonly ulong _setLayout, _pipelineLayout, _descriptorPool, _sampler, _commandPool;
    private readonly ulong _opaque, _translucent, _depthOnly, _overlay;
    private readonly Image _atlasImage;
    private readonly VulkanAtlas _atlas;
    private readonly Frame[] _frames = new Frame[FramesInFlight];
    private readonly List<(Buffer Vertices, Buffer Indices, int IndexCount)> _meshes = [];
    private readonly ulong _queries;

    // Targets, at the size last drawn.
    private Image _multisample, _depth, _resolved;
    private int _targetWidth, _targetHeight;
    private int _resolvedLayout = LayoutUndefined;

    // The window's swap chain; none headless.
    private readonly ulong _surface;
    private ulong _swapchain;
    private ulong[] _swapImages = [], _presentSemaphores = [];
    private int _swapFormat;
    // The images' size, and the window's size they were made for: the surface can give another (smaller while a
    // resize is under way, as X11's size lags the surface's), and copying past the images' edge loses the device.
    private uint _swapWidth, _swapHeight;
    private int _swapForWidth, _swapForHeight;
    private bool _swapStale;
    private string? _swapDescribed;

    private int _frameIndex;
    private bool _drawn;
    private readonly List<(int X, int Y, int Width, int Height, byte[] Coverage)> _pendingAtlas = [];
    private OverlayVertex[] _overlayVertices = [];
    private readonly List<(float Depth, DrawItem Item)> _translucentItems = [];

    public string Name => $"Vulkan ({_deviceName})";
    public int Width { get; private set; }
    public int Height { get; private set; }
    public IOverlayAtlas Atlas => _atlas;
    public RenderStats Stats { get; private set; }
    private int _drawCalls, _triangles;

    private struct Buffer
    {
        public ulong Handle, Memory;
        public ulong Size;
        public byte* Mapped;
    }

    private struct Image
    {
        public ulong Handle, Memory, View;
    }

    // What one frame in flight owns: its commands, the fence that says the GPU is done with them, the semaphore the
    // swap chain signals when its image is free, the frame's uniforms and the vertices and atlas uploads it reads.
    private struct Frame
    {
        public IntPtr Commands;
        public ulong Fence, Acquired, DescriptorSet;
        public Buffer Uniforms, Overlay, Staging;
    }

    // With a window (an X11 display and window), frames go to a swap chain on it; without one, to an offscreen image
    // of `size`.
    public VulkanRenderer(IntPtr display, ulong window, Func<(int Width, int Height)> size, bool vsync)
    {
        _size = size;
        _vsync = vsync;
        bool debug = Environment.GetEnvironmentVariable("VULKAN_DEBUG") == "1";
        (_instance, _messenger) = CreateInstance(debug, windowed: display != IntPtr.Zero);
        if (display != IntPtr.Zero)
        {
            var info = new XlibSurfaceCreateInfo { SType = StXlibSurfaceCreateInfoKhr, Display = display, Window = window };
            ulong surface;
            Check(vkCreateXlibSurfaceKHR(_instance, &info, null, &surface), "vkCreateXlibSurfaceKHR");
            _surface = surface;
        }
        (_physical, _queueFamily, _deviceName) = ChoosePhysicalDevice();

        byte* properties = stackalloc byte[824];
        vkGetPhysicalDeviceProperties(_physical, properties);
        uint maxPush = *(uint*) (properties + 296 + 32);
        if (maxPush < (uint) sizeof(DrawConstants))
            throw new InvalidOperationException($"{_deviceName} has {maxPush} bytes of push constants, fewer than the {sizeof(DrawConstants)} the scene needs");
        uint queueCount = 0;
        vkGetPhysicalDeviceQueueFamilyProperties(_physical, &queueCount, null);
        var families = new QueueFamilyProperties[queueCount];
        fixed (QueueFamilyProperties* f = families) vkGetPhysicalDeviceQueueFamilyProperties(_physical, &queueCount, f);
        _timestampPeriod = families[_queueFamily].TimestampValidBits > 0 ? *(float*) (properties + 296 + 424) : 0;

        byte* memory = stackalloc byte[520];
        vkGetPhysicalDeviceMemoryProperties(_physical, memory);
        _memoryTypes = new uint[*(uint*) memory];
        for (int i = 0; i < _memoryTypes.Length; i++) _memoryTypes[i] = *(uint*) (memory + 4 + i * 8);

        _device = CreateDevice(_physical, _queueFamily, windowed: _surface != 0);
        IntPtr queue;
        vkGetDeviceQueue(_device, _queueFamily, 0, &queue);
        _queue = queue;

        var poolInfo = new CommandPoolCreateInfo { SType = StCommandPoolCreateInfo, Flags = 0x2 /* RESET_COMMAND_BUFFER */, QueueFamilyIndex = _queueFamily };
        ulong pool;
        Check(vkCreateCommandPool(_device, &poolInfo, null, &pool), "vkCreateCommandPool");
        _commandPool = pool;

        // One set for everything: the frame's uniforms (binding 0) and the atlas (1). Each draw's constants are
        // pushed, as are the overlay's viewport size.
        var bindings = stackalloc DescriptorSetLayoutBinding[2];
        bindings[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorUniformBuffer, DescriptorCount = 1, StageFlags = StageVertex | StageFragment };
        bindings[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = DescriptorCombinedImageSampler, DescriptorCount = 1, StageFlags = StageFragment };
        var setInfo = new DescriptorSetLayoutCreateInfo { SType = StDescriptorSetLayoutCreateInfo, BindingCount = 2, Bindings = bindings };
        ulong setLayout;
        Check(vkCreateDescriptorSetLayout(_device, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var push = new PushConstantRange { StageFlags = StageVertex | StageFragment, Size = (uint) sizeof(DrawConstants) };
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StPipelineLayoutCreateInfo, SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &push,
        };
        ulong pipelineLayout;
        Check(vkCreatePipelineLayout(_device, &layoutInfo, null, &pipelineLayout), "vkCreatePipelineLayout");
        _pipelineLayout = pipelineLayout;

        ulong sceneVertex = ShaderModule("Scene.vert.spv"), sceneFragment = ShaderModule("Scene.frag.spv");
        ulong overlayVertex = ShaderModule("Overlay.vert.spv"), overlayFragment = ShaderModule("Overlay.frag.spv");
        // Straight alpha over what is there, the colour's own alpha kept as coverage, as on Metal and Direct3D.
        _opaque = Pipeline(sceneVertex, sceneFragment, overlay: false, blend: false, writeColor: true, depthTest: true, depthWrite: true);
        _depthOnly = Pipeline(sceneVertex, sceneFragment, overlay: false, blend: false, writeColor: false, depthTest: true, depthWrite: true);
        _translucent = Pipeline(sceneVertex, sceneFragment, overlay: false, blend: true, writeColor: true, depthTest: true, depthWrite: false);
        _overlay = Pipeline(overlayVertex, overlayFragment, overlay: true, blend: true, writeColor: true, depthTest: false, depthWrite: false);
        foreach (ulong module in new[] { sceneVertex, sceneFragment, overlayVertex, overlayFragment }) vkDestroyShaderModule(_device, module, null);

        var samplerInfo = new SamplerCreateInfo
        {
            SType = StSamplerCreateInfo, MagFilter = 1, MinFilter = 1 /* LINEAR */, MipmapMode = 0,
            AddressModeU = 2, AddressModeV = 2, AddressModeW = 2 /* CLAMP_TO_EDGE */, MaxLod = 0.25f, CompareOp = CompareNever,
        };
        ulong sampler;
        Check(vkCreateSampler(_device, &samplerInfo, null, &sampler), "vkCreateSampler");
        _sampler = sampler;

        _atlasImage = CreateImage(OverlayAtlas.Size, OverlayAtlas.Size, FormatR8Unorm, 1, ImageSampled | ImageTransferDst, AspectColor);
        _atlas = new VulkanAtlas(this);
        // The atlas starts cleared and ready to sample: what isn't uploaded yet reads as no coverage.
        Submit(commands =>
        {
            Barrier(commands, _atlasImage.Handle, AspectColor, LayoutUndefined, LayoutTransferDst, PipelineTopOfPipe, 0, PipelineClear, AccessTransferWrite);
            var clear = new ClearValue();
            var range = SubresourceRange.Of(AspectColor);
            vkCmdClearColorImage(commands, _atlasImage.Handle, LayoutTransferDst, &clear, 1, &range);
            Barrier(commands, _atlasImage.Handle, AspectColor, LayoutTransferDst, LayoutShaderReadOnly, PipelineClear, AccessTransferWrite,
                PipelineFragmentShader, AccessShaderRead);
        });

        var poolSizes = stackalloc DescriptorPoolSize[2];
        poolSizes[0] = new DescriptorPoolSize { Type = DescriptorUniformBuffer, DescriptorCount = FramesInFlight };
        poolSizes[1] = new DescriptorPoolSize { Type = DescriptorCombinedImageSampler, DescriptorCount = FramesInFlight };
        var descriptorPoolInfo = new DescriptorPoolCreateInfo { SType = StDescriptorPoolCreateInfo, MaxSets = FramesInFlight, PoolSizeCount = 2, PoolSizes = poolSizes };
        ulong descriptorPool;
        Check(vkCreateDescriptorPool(_device, &descriptorPoolInfo, null, &descriptorPool), "vkCreateDescriptorPool");
        _descriptorPool = descriptorPool;
        for (int i = 0; i < FramesInFlight; i++) _frames[i] = CreateFrame();

        if (_surface == 0 && _timestampPeriod > 0)
        {
            var queryInfo = new QueryPoolCreateInfo { SType = StQueryPoolCreateInfo, QueryType = 2 /* TIMESTAMP */, QueryCount = 2 };
            ulong queries;
            Check(vkCreateQueryPool(_device, &queryInfo, null, &queries), "vkCreateQueryPool");
            _queries = queries;
        }
        Log.Info($"Renderer: {Name}");
    }

    private static (IntPtr Instance, ulong Messenger) CreateInstance(bool debug, bool windowed)
    {
        uint version = 0;
        if (vkEnumerateInstanceVersion(&version) != Success || version < ApiVersion13)
            throw new InvalidOperationException("Vulkan 1.3 is not available (the Vulkan loader is older)");
        const string validation = "VK_LAYER_KHRONOS_validation";
        bool layer = debug && HasLayer(validation);
        if (debug && !layer) Log.Warn("VULKAN_DEBUG: no validation layer (apt install vulkan-validationlayers)");
        var extensions = new List<string>();
        if (windowed) extensions.AddRange(["VK_KHR_surface", "VK_KHR_xlib_surface"]);
        if (layer) extensions.Add("VK_EXT_debug_utils");

        using var strings = new NativeStrings();
        var app = new ApplicationInfo
        {
            SType = StApplicationInfo, ApplicationName = strings.Add("Cubicolor"), EngineName = strings.Add("Cubicolor"), ApiVersion = ApiVersion13,
        };
        byte* layerName = strings.Add(validation);
        byte** extensionNames = stackalloc byte*[extensions.Count];
        for (int i = 0; i < extensions.Count; i++) extensionNames[i] = strings.Add(extensions[i]);
        var info = new InstanceCreateInfo
        {
            SType = StInstanceCreateInfo, ApplicationInfo = &app, EnabledLayerCount = layer ? 1u : 0, EnabledLayerNames = &layerName,
            EnabledExtensionCount = (uint) extensions.Count, EnabledExtensionNames = extensionNames,
        };
        IntPtr instance;
        Check(vkCreateInstance(&info, null, &instance), "vkCreateInstance");
        if (!layer) return (instance, 0);

        var messengerInfo = new DebugUtilsMessengerCreateInfo
        {
            SType = StDebugUtilsMessengerCreateInfoExt, MessageSeverity = 0x100 | 0x1000 /* WARNING, ERROR */,
            MessageType = 0x1 | 0x2 | 0x4 /* GENERAL, VALIDATION, PERFORMANCE */, UserCallback = &OnDebugMessage,
        };
        var create = (delegate* unmanaged<IntPtr, DebugUtilsMessengerCreateInfo*, void*, ulong*, int>)
            vkGetInstanceProcAddr(instance, strings.Add("vkCreateDebugUtilsMessengerEXT"));
        ulong messenger = 0;
        if (create != null) Check(create(instance, &messengerInfo, null, &messenger), "vkCreateDebugUtilsMessengerEXT");
        return (instance, messenger);
    }

    private static bool HasLayer(string name)
    {
        uint count = 0;
        vkEnumerateInstanceLayerProperties(&count, null);
        const int size = 520;   // VkLayerProperties: the name (256), two versions, the description (256)
        var properties = new byte[count * size];
        fixed (byte* p = properties)
        {
            vkEnumerateInstanceLayerProperties(&count, p);
            for (int i = 0; i < count; i++)
                if (Marshal.PtrToStringUTF8((IntPtr) (p + i * size)) == name) return true;
        }
        return false;
    }

    // With VULKAN_DEBUG=1 and the validation layer installed: what it finds, into the log (as MTL_DEBUG_LAYER and
    // D3D11_DEBUG do).
    [UnmanagedCallersOnly]
    private static uint OnDebugMessage(uint severity, uint types, byte* data, void* user)
    {
        string message = Marshal.PtrToStringUTF8(*(IntPtr*) (data + 40)) ?? "";
        if (severity >= 0x1000) Log.Error($"Vulkan: {message}");
        else Log.Warn($"Vulkan: {message}");
        return 0;
    }

    // The GPU to draw with: one with Vulkan 1.3 and a graphics queue (that can present to the window, with one),
    // a discrete GPU before an integrated one before a software one (lavapipe, which a machine without a driver has).
    private (IntPtr Device, uint Family, string Name) ChoosePhysicalDevice()
    {
        uint count = 0;
        Check(vkEnumeratePhysicalDevices(_instance, &count, null), "vkEnumeratePhysicalDevices");
        var devices = new IntPtr[count];
        fixed (IntPtr* d = devices) Check(vkEnumeratePhysicalDevices(_instance, &count, d), "vkEnumeratePhysicalDevices");
        (IntPtr Device, uint Family, string Name, int Rank)? best = null;
        byte* properties = stackalloc byte[824];
        foreach (IntPtr device in devices)
        {
            vkGetPhysicalDeviceProperties(device, properties);
            uint api = *(uint*) properties;
            int type = *(int*) (properties + 16);
            string name = Marshal.PtrToStringUTF8((IntPtr) (properties + 20)) ?? "?";
            if (api < ApiVersion13) continue;
            var features13 = new PhysicalDeviceVulkan13Features { SType = StPhysicalDeviceVulkan13Features };
            var features = new PhysicalDeviceFeatures2 { SType = StPhysicalDeviceFeatures2, Next = &features13 };
            vkGetPhysicalDeviceFeatures2(device, &features);
            if (features13.DynamicRendering == 0 || features13.Synchronization2 == 0) continue;
            uint? family = GraphicsFamily(device);
            if (family == null) continue;
            int rank = type switch { DeviceDiscrete => 4, DeviceIntegrated => 3, DeviceVirtual => 2, DeviceCpu => 0, _ => 1 };
            if (best == null || rank > best.Value.Rank) best = (device, family.Value, name, rank);
        }
        if (best == null) throw new InvalidOperationException("No GPU with Vulkan 1.3" + (_surface != 0 ? " that can show the window" : ""));
        if (best.Value.Rank == 0) Log.Warn($"Renderer: no Vulkan GPU driver, drawing in software ({best.Value.Name})");
        return (best.Value.Device, best.Value.Family, best.Value.Name);
    }

    private uint? GraphicsFamily(IntPtr device)
    {
        uint count = 0;
        vkGetPhysicalDeviceQueueFamilyProperties(device, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* f = families) vkGetPhysicalDeviceQueueFamilyProperties(device, &count, f);
        for (uint i = 0; i < count; i++)
        {
            if ((families[i].QueueFlags & QueueGraphics) == 0) continue;
            if (_surface != 0)
            {
                uint supported = 0;
                vkGetPhysicalDeviceSurfaceSupportKHR(device, i, _surface, &supported);
                if (supported == 0) continue;
            }
            return i;
        }
        return null;
    }

    private static IntPtr CreateDevice(IntPtr physical, uint family, bool windowed)
    {
        using var strings = new NativeStrings();
        float priority = 1;
        var queueInfo = new DeviceQueueCreateInfo { SType = StDeviceQueueCreateInfo, QueueFamilyIndex = family, QueueCount = 1, QueuePriorities = &priority };
        var features13 = new PhysicalDeviceVulkan13Features { SType = StPhysicalDeviceVulkan13Features, DynamicRendering = 1, Synchronization2 = 1 };
        byte* swapchain = strings.Add("VK_KHR_swapchain");
        var info = new DeviceCreateInfo
        {
            SType = StDeviceCreateInfo, Next = &features13, QueueCreateInfoCount = 1, QueueCreateInfos = &queueInfo,
            EnabledExtensionCount = windowed ? 1u : 0, EnabledExtensionNames = &swapchain,
        };
        IntPtr device;
        Check(vkCreateDevice(physical, &info, null, &device), "vkCreateDevice");
        return device;
    }

    private ulong ShaderModule(string name)
    {
        using Stream stream = typeof(VulkanRenderer).Assembly.GetManifestResourceStream("Shaders/" + name)
                              ?? throw new InvalidOperationException($"The shader {name} is not embedded (built on Linux, with glslc?)");
        var code = new byte[stream.Length];
        stream.ReadExactly(code);
        fixed (byte* p = code)
        {
            var info = new ShaderModuleCreateInfo { SType = StShaderModuleCreateInfo, CodeSize = (nuint) code.Length, Code = (uint*) p };
            ulong module;
            Check(vkCreateShaderModule(_device, &info, null, &module), $"Loading {name}");
            return module;
        }
    }

    private ulong Pipeline(ulong vertex, ulong fragment, bool overlay, bool blend, bool writeColor, bool depthTest, bool depthWrite)
    {
        byte* main = stackalloc byte[] { (byte) 'm', (byte) 'a', (byte) 'i', (byte) 'n', 0 };
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { SType = StPipelineShaderStageCreateInfo, Stage = StageVertex, Module = vertex, Name = main };
        stages[1] = new PipelineShaderStageCreateInfo { SType = StPipelineShaderStageCreateInfo, Stage = StageFragment, Module = fragment, Name = main };

        var binding = new VertexInputBindingDescription { Binding = 0, Stride = (uint) (overlay ? OverlayVertex.Stride : MeshVertex.Stride) };
        var attributes = stackalloc VertexInputAttributeDescription[3];
        if (overlay)
        {
            attributes[0] = new VertexInputAttributeDescription { Location = 0, Format = FormatR32G32Sfloat, Offset = 0 };
            attributes[1] = new VertexInputAttributeDescription { Location = 1, Format = FormatR32G32Sfloat, Offset = 8 };
            attributes[2] = new VertexInputAttributeDescription { Location = 2, Format = FormatR32G32B32A32Sfloat, Offset = 16 };
        }
        else
        {
            attributes[0] = new VertexInputAttributeDescription { Location = 0, Format = FormatR32G32B32Sfloat, Offset = 0 };
            attributes[1] = new VertexInputAttributeDescription { Location = 1, Format = FormatR32G32B32Sfloat, Offset = 12 };
        }
        var vertexInput = new PipelineVertexInputStateCreateInfo
        {
            SType = StPipelineVertexInputStateCreateInfo, VertexBindingDescriptionCount = 1, VertexBindingDescriptions = &binding,
            VertexAttributeDescriptionCount = overlay ? 3u : 2, VertexAttributeDescriptions = attributes,
        };
        var inputAssembly = new PipelineInputAssemblyStateCreateInfo { SType = StPipelineInputAssemblyStateCreateInfo, Topology = TriangleList };
        var viewport = new PipelineViewportStateCreateInfo { SType = StPipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
        // Both sides drawn, as Metal does by default: nothing in the scene relies on culling.
        var rasterization = new PipelineRasterizationStateCreateInfo { SType = StPipelineRasterizationStateCreateInfo, LineWidth = 1 };
        var multisample = new PipelineMultisampleStateCreateInfo { SType = StPipelineMultisampleStateCreateInfo, RasterizationSamples = Samples };
        var depthStencil = new PipelineDepthStencilStateCreateInfo
        {
            SType = StPipelineDepthStencilStateCreateInfo, DepthTestEnable = depthTest ? 1u : 0, DepthWriteEnable = depthWrite ? 1u : 0,
            DepthCompareOp = depthTest ? CompareLessOrEqual : CompareAlways,
        };
        var attachment = new PipelineColorBlendAttachmentState
        {
            BlendEnable = blend ? 1u : 0,
            SrcColorBlendFactor = BlendSrcAlpha, DstColorBlendFactor = BlendOneMinusSrcAlpha,
            SrcAlphaBlendFactor = BlendOne, DstAlphaBlendFactor = BlendOneMinusSrcAlpha,
            ColorWriteMask = writeColor ? 0xFu : 0,
        };
        var colorBlend = new PipelineColorBlendStateCreateInfo { SType = StPipelineColorBlendStateCreateInfo, AttachmentCount = 1, Attachments = &attachment };
        int* dynamicStates = stackalloc int[] { DynamicViewport, DynamicScissor };
        var dynamic = new PipelineDynamicStateCreateInfo { SType = StPipelineDynamicStateCreateInfo, DynamicStateCount = 2, DynamicStates = dynamicStates };
        int colorFormat = ColorFormat;
        var rendering = new PipelineRenderingCreateInfo
        {
            SType = StPipelineRenderingCreateInfo, ColorAttachmentCount = 1, ColorAttachmentFormats = &colorFormat, DepthAttachmentFormat = DepthFormat,
        };
        var info = new GraphicsPipelineCreateInfo
        {
            SType = StGraphicsPipelineCreateInfo, Next = &rendering, StageCount = 2, Stages = stages, VertexInputState = &vertexInput,
            InputAssemblyState = &inputAssembly, ViewportState = &viewport, RasterizationState = &rasterization, MultisampleState = &multisample,
            DepthStencilState = &depthStencil, ColorBlendState = &colorBlend, DynamicState = &dynamic, Layout = _pipelineLayout,
            BasePipelineIndex = -1,
        };
        ulong pipeline;
        Check(vkCreateGraphicsPipelines(_device, 0, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
        return pipeline;
    }

    private Frame CreateFrame()
    {
        var frame = new Frame();
        var allocate = new CommandBufferAllocateInfo { SType = StCommandBufferAllocateInfo, CommandPool = _commandPool, CommandBufferCount = 1 };
        IntPtr commands;
        Check(vkAllocateCommandBuffers(_device, &allocate, &commands), "vkAllocateCommandBuffers");
        frame.Commands = commands;
        var fenceInfo = new FlagsCreateInfo { SType = StFenceCreateInfo, Flags = 0x1 /* SIGNALED */ };
        ulong fence, acquired;
        Check(vkCreateFence(_device, &fenceInfo, null, &fence), "vkCreateFence");
        frame.Fence = fence;
        var semaphoreInfo = new FlagsCreateInfo { SType = StSemaphoreCreateInfo };
        Check(vkCreateSemaphore(_device, &semaphoreInfo, null, &acquired), "vkCreateSemaphore");
        frame.Acquired = acquired;
        frame.Uniforms = CreateBuffer((ulong) sizeof(FrameConstants), BufferUniform, MemoryHostVisible | MemoryHostCoherent);

        ulong setLayout = _setLayout, set;
        var setInfo = new DescriptorSetAllocateInfo { SType = StDescriptorSetAllocateInfo, DescriptorPool = _descriptorPool, DescriptorSetCount = 1, SetLayouts = &setLayout };
        Check(vkAllocateDescriptorSets(_device, &setInfo, &set), "vkAllocateDescriptorSets");
        frame.DescriptorSet = set;
        var bufferInfo = new DescriptorBufferInfo { Buffer = frame.Uniforms.Handle, Range = (ulong) sizeof(FrameConstants) };
        var imageInfo = new DescriptorImageInfo { Sampler = _sampler, ImageView = _atlasImage.View, ImageLayout = LayoutShaderReadOnly };
        var writes = stackalloc WriteDescriptorSet[2];
        writes[0] = new WriteDescriptorSet { SType = StWriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorUniformBuffer, BufferInfo = &bufferInfo };
        writes[1] = new WriteDescriptorSet { SType = StWriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorCombinedImageSampler, ImageInfo = &imageInfo };
        vkUpdateDescriptorSets(_device, 2, writes, 0, null);
        return frame;
    }

    // Memory and resources

    private uint MemoryType(uint allowed, uint wanted)
    {
        for (int i = 0; i < _memoryTypes.Length; i++)
            if ((allowed & (1u << i)) != 0 && (_memoryTypes[i] & wanted) == wanted) return (uint) i;
        throw new InvalidOperationException($"No Vulkan memory type with properties 0x{wanted:X}");
    }

    private ulong Allocate(MemoryRequirements requirements, uint properties)
    {
        var info = new MemoryAllocateInfo { SType = StMemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = MemoryType(requirements.MemoryTypeBits, properties) };
        ulong memory;
        Check(vkAllocateMemory(_device, &info, null, &memory), "vkAllocateMemory");
        return memory;
    }

    private Buffer CreateBuffer(ulong size, uint usage, uint properties)
    {
        var info = new BufferCreateInfo { SType = StBufferCreateInfo, Size = Math.Max(size, 4), Usage = usage };
        ulong handle;
        Check(vkCreateBuffer(_device, &info, null, &handle), "vkCreateBuffer");
        MemoryRequirements requirements;
        vkGetBufferMemoryRequirements(_device, handle, &requirements);
        ulong memory = Allocate(requirements, properties);
        Check(vkBindBufferMemory(_device, handle, memory, 0), "vkBindBufferMemory");
        void* mapped = null;
        if ((properties & MemoryHostVisible) != 0) Check(vkMapMemory(_device, memory, 0, ulong.MaxValue, 0, &mapped), "vkMapMemory");
        return new Buffer { Handle = handle, Memory = memory, Size = info.Size, Mapped = (byte*) mapped };
    }

    private void Destroy(ref Buffer buffer)
    {
        if (buffer.Handle == 0) return;
        vkDestroyBuffer(_device, buffer.Handle, null);
        vkFreeMemory(_device, buffer.Memory, null);
        buffer = default;
    }

    // A host-visible buffer at least `size` bytes, grown (to twice what it was, at least) when it is smaller.
    private void Ensure(ref Buffer buffer, ulong size, uint usage)
    {
        if (buffer.Handle != 0 && buffer.Size >= size) return;
        ulong grown = Math.Max(size, buffer.Size * 2);
        Destroy(ref buffer);
        buffer = CreateBuffer(grown, usage, MemoryHostVisible | MemoryHostCoherent);
    }

    private Image CreateImage(int width, int height, int format, int samples, uint usage, uint aspect)
    {
        bool transient = (usage & ImageTransientAttachment) != 0;
        var info = new ImageCreateInfo
        {
            SType = StImageCreateInfo, ImageType = 1 /* 2D */, Format = format, Extent = new Extent3D { Width = (uint) width, Height = (uint) height, Depth = 1 },
            MipLevels = 1, ArrayLayers = 1, Samples = (uint) samples, Tiling = 0 /* OPTIMAL */, Usage = usage, InitialLayout = LayoutUndefined,
        };
        ulong handle;
        Check(vkCreateImage(_device, &info, null, &handle), "vkCreateImage");
        MemoryRequirements requirements;
        vkGetImageMemoryRequirements(_device, handle, &requirements);
        // A multisampled target lives only during the pass: lazily allocated memory where the GPU has it (tilers),
        // device-local otherwise.
        bool lazy = transient && Array.Exists(_memoryTypes, t => (t & MemoryLazilyAllocated) != 0);
        ulong memory = Allocate(requirements, MemoryDeviceLocal | (lazy ? MemoryLazilyAllocated : 0));
        Check(vkBindImageMemory(_device, handle, memory, 0), "vkBindImageMemory");
        var viewInfo = new ImageViewCreateInfo { SType = StImageViewCreateInfo, Image = handle, ViewType = 1 /* 2D */, Format = format, SubresourceRange = SubresourceRange.Of(aspect) };
        ulong view;
        Check(vkCreateImageView(_device, &viewInfo, null, &view), "vkCreateImageView");
        return new Image { Handle = handle, Memory = memory, View = view };
    }

    private void Destroy(ref Image image)
    {
        if (image.Handle == 0) return;
        vkDestroyImageView(_device, image.View, null);
        vkDestroyImage(_device, image.Handle, null);
        vkFreeMemory(_device, image.Memory, null);
        image = default;
    }

    private static void Barrier(IntPtr commands, ulong image, uint aspect, int from, int to, ulong srcStage, ulong srcAccess, ulong dstStage, ulong dstAccess)
    {
        var barrier = new ImageMemoryBarrier2
        {
            SType = StImageMemoryBarrier2, SrcStageMask = srcStage, SrcAccessMask = srcAccess, DstStageMask = dstStage, DstAccessMask = dstAccess,
            OldLayout = from, NewLayout = to, SrcQueueFamilyIndex = ~0u, DstQueueFamilyIndex = ~0u, Image = image, SubresourceRange = SubresourceRange.Of(aspect),
        };
        var dependency = new DependencyInfo { SType = StDependencyInfo, ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        vkCmdPipelineBarrier2(commands, &dependency);
    }

    // Records commands into a buffer of their own, runs them and waits: for uploads at startup and read-backs.
    private void Submit(Action<IntPtr> record)
    {
        var allocate = new CommandBufferAllocateInfo { SType = StCommandBufferAllocateInfo, CommandPool = _commandPool, CommandBufferCount = 1 };
        IntPtr commands;
        Check(vkAllocateCommandBuffers(_device, &allocate, &commands), "vkAllocateCommandBuffers");
        var begin = new CommandBufferBeginInfo { SType = StCommandBufferBeginInfo, Flags = 0x1 /* ONE_TIME_SUBMIT */ };
        Check(vkBeginCommandBuffer(commands, &begin), "vkBeginCommandBuffer");
        record(commands);
        Check(vkEndCommandBuffer(commands), "vkEndCommandBuffer");
        var fenceInfo = new FlagsCreateInfo { SType = StFenceCreateInfo };
        ulong fence;
        Check(vkCreateFence(_device, &fenceInfo, null, &fence), "vkCreateFence");
        var commandInfo = new CommandBufferSubmitInfo { SType = StCommandBufferSubmitInfo, CommandBuffer = commands };
        var submit = new SubmitInfo2 { SType = StSubmitInfo2, CommandBufferInfoCount = 1, CommandBufferInfos = &commandInfo };
        Check(vkQueueSubmit2(_queue, 1, &submit, fence), "vkQueueSubmit2");
        Check(vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        vkDestroyFence(_device, fence, null);
        FreeCommandBuffer(_device, _commandPool, commands);
    }

    public MeshHandle Upload(MeshData mesh)
    {
        ReadOnlySpan<byte> vertices = MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()), indices = MemoryMarshal.AsBytes(mesh.Indices.AsSpan());
        Buffer vertexBuffer = CreateBuffer((ulong) vertices.Length, BufferVertex | BufferTransferDst, MemoryDeviceLocal);
        Buffer indexBuffer = CreateBuffer((ulong) indices.Length, BufferIndex | BufferTransferDst, MemoryDeviceLocal);
        Buffer staging = CreateBuffer((ulong) (vertices.Length + indices.Length), BufferTransferSrc, MemoryHostVisible | MemoryHostCoherent);
        vertices.CopyTo(new Span<byte>(staging.Mapped, vertices.Length));
        indices.CopyTo(new Span<byte>(staging.Mapped + vertices.Length, indices.Length));
        ulong vertexBytes = (ulong) vertices.Length, indexBytes = (ulong) indices.Length;
        Submit(commands =>
        {
            ulong* region = stackalloc ulong[3] { 0, 0, vertexBytes };   // VkBufferCopy: source, destination, size
            vkCmdCopyBuffer(commands, staging.Handle, vertexBuffer.Handle, 1, region);
            region[0] = vertexBytes;
            region[2] = indexBytes;
            vkCmdCopyBuffer(commands, staging.Handle, indexBuffer.Handle, 1, region);
        });
        Destroy(ref staging);
        _meshes.Add((vertexBuffer, indexBuffer, mesh.Indices.Length));
        return new MeshHandle(_meshes.Count - 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameConstants
    {
        public Matrix4x4 ViewProjection;
        public Vector4 LightDirection, Ambient, Diffuse, ViewDirection, Specular;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawConstants
    {
        public Matrix4x4 Model;
        public Vector4 Color, Accent, Pattern, PaintUp, DrainUp;
    }

    // Drawing

    public bool Draw(Scene scene, ReadOnlySpan<OverlayVertex> underlay, ReadOnlySpan<OverlayVertex> overlay)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _drawCalls = _triangles = 0;
        (int width, int height) = _size();
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        ref Frame frame = ref _frames[_frameIndex];
        ulong fence = frame.Fence;
        Check(vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");

        uint imageIndex = 0;
        if (_surface != 0)
        {
            if (!AcquireSwapImage(width, height, frame.Acquired, out imageIndex)) return false;
        }
        Check(vkResetFences(_device, 1, &fence), "vkResetFences");
        EnsureTargets(width, height);

        IntPtr commands = frame.Commands;
        Check(vkResetCommandBuffer(commands, 0), "vkResetCommandBuffer");
        var begin = new CommandBufferBeginInfo { SType = StCommandBufferBeginInfo, Flags = 0x1 /* ONE_TIME_SUBMIT */ };
        Check(vkBeginCommandBuffer(commands, &begin), "vkBeginCommandBuffer");
        if (_queries != 0)
        {
            vkCmdResetQueryPool(commands, _queries, 0, 2);
            vkCmdWriteTimestamp2(commands, PipelineTopOfPipe, _queries, 0);
        }
        UploadAtlas(ref frame, commands);

        Lighting light = scene.Lighting;
        *(FrameConstants*) frame.Uniforms.Mapped = new FrameConstants
        {
            ViewProjection = scene.View * scene.Projection,
            LightDirection = new Vector4(Vector3.Normalize(light.Direction), 0),
            Ambient = new Vector4(light.Ambient, 0),
            Diffuse = new Vector4(light.Diffuse, 0),
            ViewDirection = new Vector4(scene.ViewDirection, 0),
            Specular = new Vector4(light.Specular, light.Shininess, 0, 0),
        };
        int total = underlay.Length + overlay.Length;
        if (total > 0)
        {
            if (_overlayVertices.Length < total) _overlayVertices = new OverlayVertex[Math.Max(total, _overlayVertices.Length * 2)];
            underlay.CopyTo(_overlayVertices);
            overlay.CopyTo(_overlayVertices.AsSpan(underlay.Length));
            Ensure(ref frame.Overlay, (ulong) (total * OverlayVertex.Stride), BufferVertex);
            MemoryMarshal.AsBytes(_overlayVertices.AsSpan(0, total)).CopyTo(new Span<byte>(frame.Overlay.Mapped, total * OverlayVertex.Stride));
        }

        // The targets: the multisampled ones begin anew each frame; the resolved image waits for the last copy out
        // of it to finish.
        Barrier(commands, _multisample.Handle, AspectColor, LayoutUndefined, LayoutColorAttachment,
            PipelineColorAttachmentOutput, 0, PipelineColorAttachmentOutput, AccessColorAttachmentWrite);
        Barrier(commands, _depth.Handle, AspectDepth, LayoutUndefined, LayoutDepthAttachment,
            PipelineEarlyFragmentTests | PipelineLateFragmentTests, 0, PipelineEarlyFragmentTests | PipelineLateFragmentTests,
            AccessDepthStencilAttachmentRead | AccessDepthStencilAttachmentWrite);
        Barrier(commands, _resolved.Handle, AspectColor, LayoutUndefined, LayoutColorAttachment,
            PipelineAllTransfer, 0, PipelineColorAttachmentOutput, AccessColorAttachmentWrite);

        Vector4 background = scene.Background;
        var color = new RenderingAttachmentInfo
        {
            SType = StRenderingAttachmentInfo, ImageView = _multisample.View, ImageLayout = LayoutColorAttachment,
            ResolveMode = 0x2 /* AVERAGE */, ResolveImageView = _resolved.View, ResolveImageLayout = LayoutColorAttachment,
            LoadOp = 1 /* CLEAR */, StoreOp = 1 /* DONT_CARE */,
            // A transparent background (for images to lay over others) clears to premultiplied colour.
            ClearValue = new ClearValue { R = background.X * background.W, G = background.Y * background.W, B = background.Z * background.W, A = background.W },
        };
        var depth = new RenderingAttachmentInfo
        {
            SType = StRenderingAttachmentInfo, ImageView = _depth.View, ImageLayout = LayoutDepthAttachment, LoadOp = 1, StoreOp = 1,
            ClearValue = new ClearValue { R = 1 },
        };
        var rendering = new RenderingInfo
        {
            SType = StRenderingInfo, RenderArea = new Rect2D { Width = (uint) width, Height = (uint) height }, LayerCount = 1,
            ColorAttachmentCount = 1, ColorAttachments = &color, DepthAttachment = &depth,
        };
        vkCmdBeginRendering(commands, &rendering);
        // Flipped, so y points up in clip space as on Metal and Direct3D.
        var viewport = new Viewport { Y = height, Width = width, Height = -height, MaxDepth = 1 };
        var scissor = new Rect2D { Width = (uint) width, Height = (uint) height };
        vkCmdSetViewport(commands, 0, 1, &viewport);
        vkCmdSetScissor(commands, 0, 1, &scissor);
        ulong set = frame.DescriptorSet;
        vkCmdBindDescriptorSets(commands, BindGraphics, _pipelineLayout, 0, 1, &set, 0, null);

        if (underlay.Length > 0) DrawOverlay(commands, frame.Overlay.Handle, 0, underlay.Length, width, height);

        vkCmdBindPipeline(commands, BindGraphics, _opaque);
        foreach (DrawItem item in scene.Items)
            if (item.Color.W >= 1f) DrawMesh(commands, item);
        _translucentItems.Clear();
        foreach (DrawItem item in scene.Items)
            if (item.Color.W < 1f && item.Color.W > 0f)
                _translucentItems.Add((Vector3.Transform(item.Model.Translation, scene.View).Z, item));
        if (_translucentItems.Count > 0)
        {
            // A translucent mesh fades as one object: its depth first (no colour), then its colour only where it is the
            // nearest surface, so each pixel blends it exactly once. View space looks down -z: the farthest has the
            // smallest z.
            _translucentItems.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            foreach (var (_, item) in _translucentItems)
            {
                vkCmdBindPipeline(commands, BindGraphics, _depthOnly);
                DrawMesh(commands, item);
                vkCmdBindPipeline(commands, BindGraphics, _translucent);
                DrawMesh(commands, item);
            }
        }

        if (overlay.Length > 0) DrawOverlay(commands, frame.Overlay.Handle, underlay.Length, overlay.Length, width, height);
        vkCmdEndRendering(commands);

        // The resolved frame is copied from: into the swap chain now, or by ReadPixels.
        Barrier(commands, _resolved.Handle, AspectColor, LayoutColorAttachment, LayoutTransferSrc,
            PipelineColorAttachmentOutput, AccessColorAttachmentWrite, PipelineAllTransfer, AccessTransferRead);
        _resolvedLayout = LayoutTransferSrc;
        if (_surface != 0) CopyToSwapImage(commands, imageIndex, width, height);
        if (_queries != 0) vkCmdWriteTimestamp2(commands, PipelineBottomOfPipe, _queries, 1);
        Check(vkEndCommandBuffer(commands), "vkEndCommandBuffer");

        var commandInfo = new CommandBufferSubmitInfo { SType = StCommandBufferSubmitInfo, CommandBuffer = commands };
        var wait = new SemaphoreSubmitInfo { SType = StSemaphoreSubmitInfo, Semaphore = frame.Acquired, StageMask = PipelineAllTransfer };
        var signal = new SemaphoreSubmitInfo { SType = StSemaphoreSubmitInfo, Semaphore = _surface != 0 ? _presentSemaphores[imageIndex] : 0, StageMask = PipelineAllCommands };
        var submit = new SubmitInfo2
        {
            SType = StSubmitInfo2, CommandBufferInfoCount = 1, CommandBufferInfos = &commandInfo,
            WaitSemaphoreInfoCount = _surface != 0 ? 1u : 0, WaitSemaphoreInfos = &wait,
            SignalSemaphoreInfoCount = _surface != 0 ? 1u : 0, SignalSemaphoreInfos = &signal,
        };
        Check(vkQueueSubmit2(_queue, 1, &submit, fence), "vkQueueSubmit2");
        if (_surface != 0) Present(imageIndex);

        double cpuMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Stats = new RenderStats(cpuMs, Stats.GpuMs, _drawCalls + (underlay.Length > 0 ? 1 : 0) + (overlay.Length > 0 ? 1 : 0), _triangles + total / 3, total);
        if (_surface == 0)
        {
            // Headless: wait for the GPU, which also times it.
            Check(vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
            if (_queries != 0)
            {
                ulong* ticks = stackalloc ulong[2];
                if (vkGetQueryPoolResults(_device, _queries, 0, 2, 16, ticks, 8, 0x1 /* 64-bit */) == Success)
                    Stats = Stats with { GpuMs = (ticks[1] - ticks[0]) * _timestampPeriod / 1e6 };
            }
        }
        _frameIndex = (_frameIndex + 1) % FramesInFlight;
        _drawn = true;
        Width = width;
        Height = height;
        return true;
    }

    // The resolved frame stays as it was drawn: copied into the next swap chain image and presented again, it shows the
    // same picture, under whatever Steam's overlay draws on a present.
    public bool ShowAgain()
    {
        if (_surface == 0 || !_drawn) return false;
        ref Frame frame = ref _frames[_frameIndex];
        ulong fence = frame.Fence;
        Check(vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        if (!AcquireSwapImage(Width, Height, frame.Acquired, out uint imageIndex)) return false;
        Check(vkResetFences(_device, 1, &fence), "vkResetFences");
        IntPtr commands = frame.Commands;
        Check(vkResetCommandBuffer(commands, 0), "vkResetCommandBuffer");
        var begin = new CommandBufferBeginInfo { SType = StCommandBufferBeginInfo, Flags = 0x1 /* ONE_TIME_SUBMIT */ };
        Check(vkBeginCommandBuffer(commands, &begin), "vkBeginCommandBuffer");
        CopyToSwapImage(commands, imageIndex, Width, Height);
        Check(vkEndCommandBuffer(commands), "vkEndCommandBuffer");
        var commandInfo = new CommandBufferSubmitInfo { SType = StCommandBufferSubmitInfo, CommandBuffer = commands };
        var wait = new SemaphoreSubmitInfo { SType = StSemaphoreSubmitInfo, Semaphore = frame.Acquired, StageMask = PipelineAllTransfer };
        var signal = new SemaphoreSubmitInfo { SType = StSemaphoreSubmitInfo, Semaphore = _presentSemaphores[imageIndex], StageMask = PipelineAllCommands };
        var submit = new SubmitInfo2
        {
            SType = StSubmitInfo2, CommandBufferInfoCount = 1, CommandBufferInfos = &commandInfo,
            WaitSemaphoreInfoCount = 1, WaitSemaphoreInfos = &wait, SignalSemaphoreInfoCount = 1, SignalSemaphoreInfos = &signal,
        };
        Check(vkQueueSubmit2(_queue, 1, &submit, fence), "vkQueueSubmit2");
        Present(imageIndex);
        _frameIndex = (_frameIndex + 1) % FramesInFlight;
        return true;
    }

    private void DrawOverlay(IntPtr commands, ulong vertices, int first, int count, int width, int height)
    {
        vkCmdBindPipeline(commands, BindGraphics, _overlay);
        var size = new Vector2(width, height);
        vkCmdPushConstants(commands, _pipelineLayout, StageVertex | StageFragment, 0, (uint) sizeof(Vector2), &size);
        ulong offset = 0;
        vkCmdBindVertexBuffers(commands, 0, 1, &vertices, &offset);
        vkCmdDraw(commands, (uint) count, 1, (uint) first, 0);
    }

    private void DrawMesh(IntPtr commands, DrawItem item)
    {
        var (vertices, indices, count) = _meshes[item.Mesh.Id];
        var constants = new DrawConstants
        {
            Model = item.Model,
            Color = item.Color,
            Accent = item.Accent,
            Pattern = new Vector4((float) item.Surface, item.Progress, item.Drained, 0),
            PaintUp = new Vector4(item.PaintUp == Vector3.Zero ? Vector3.UnitY : item.PaintUp, 0),
            DrainUp = new Vector4(item.DrainUp == Vector3.Zero ? Vector3.UnitY : item.DrainUp, 0),
        };
        vkCmdPushConstants(commands, _pipelineLayout, StageVertex | StageFragment, 0, (uint) sizeof(DrawConstants), &constants);
        ulong buffer = vertices.Handle, offset = 0;
        vkCmdBindVertexBuffers(commands, 0, 1, &buffer, &offset);
        vkCmdBindIndexBuffer(commands, indices.Handle, 0, 0 /* UINT16 */);
        vkCmdDrawIndexed(commands, (uint) count, 1, 0, 0, 0);
        _drawCalls++;
        _triangles += count / 3;
    }

    // What the atlas was given since the last frame, copied into it before this frame draws (and after the last one
    // has read it: the barrier waits for every fragment shader before it in the queue).
    private void UploadAtlas(ref Frame frame, IntPtr commands)
    {
        if (_pendingAtlas.Count == 0) return;
        ulong total = 0;
        foreach (var upload in _pendingAtlas) total += (ulong) upload.Coverage.Length;
        Ensure(ref frame.Staging, total, BufferTransferSrc);
        var regions = new BufferImageCopy[_pendingAtlas.Count];
        ulong offset = 0;
        for (int i = 0; i < _pendingAtlas.Count; i++)
        {
            var (x, y, width, height, coverage) = _pendingAtlas[i];
            coverage.CopyTo(new Span<byte>(frame.Staging.Mapped + offset, coverage.Length));
            regions[i] = new BufferImageCopy
            {
                BufferOffset = offset, ImageSubresource = SubresourceLayers.Color, ImageOffset = new Offset3D { X = x, Y = y },
                ImageExtent = new Extent3D { Width = (uint) width, Height = (uint) height, Depth = 1 },
            };
            offset += (ulong) coverage.Length;
        }
        _pendingAtlas.Clear();
        Barrier(commands, _atlasImage.Handle, AspectColor, LayoutShaderReadOnly, LayoutTransferDst,
            PipelineFragmentShader, 0, PipelineCopy, AccessTransferWrite);
        fixed (BufferImageCopy* r = regions) vkCmdCopyBufferToImage(commands, frame.Staging.Handle, _atlasImage.Handle, LayoutTransferDst, (uint) regions.Length, r);
        Barrier(commands, _atlasImage.Handle, AspectColor, LayoutTransferDst, LayoutShaderReadOnly,
            PipelineCopy, AccessTransferWrite, PipelineFragmentShader, AccessShaderRead);
    }

    private void EnsureTargets(int width, int height)
    {
        if (_multisample.Handle != 0 && width == _targetWidth && height == _targetHeight) return;
        // The other frame in flight may still draw into the old targets.
        Check(vkDeviceWaitIdle(_device), "vkDeviceWaitIdle");
        Destroy(ref _multisample);
        Destroy(ref _depth);
        Destroy(ref _resolved);
        _multisample = CreateImage(width, height, ColorFormat, Samples, ImageColorAttachment | ImageTransientAttachment, AspectColor);
        _depth = CreateImage(width, height, DepthFormat, Samples, ImageDepthStencilAttachment | ImageTransientAttachment, AspectDepth);
        _resolved = CreateImage(width, height, ColorFormat, 1, ImageColorAttachment | ImageTransferSrc, AspectColor);
        _resolvedLayout = LayoutUndefined;
        (_targetWidth, _targetHeight) = (width, height);
        _drawn = false;
    }

    // The swap chain

    // The next image of the swap chain, made anew first when the window's size changed or it went stale. False when
    // there is nothing to draw into (a window of no size).
    private bool AcquireSwapImage(int width, int height, ulong acquired, out uint index)
    {
        index = 0;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_swapchain == 0 || _swapStale || _swapForWidth != width || _swapForHeight != height)
                if (!CreateSwapchain(width, height)) return false;
            uint i;
            int result = vkAcquireNextImageKHR(_device, _swapchain, ulong.MaxValue, acquired, 0, &i);
            if (result == OutOfDate)
            {
                _swapStale = true;
                continue;
            }
            Check(result, "vkAcquireNextImageKHR");
            // Suboptimal still presents; the swap chain is made anew before the next frame.
            if (result == Suboptimal) _swapStale = true;
            index = i;
            return true;
        }
        return false;
    }

    private bool CreateSwapchain(int width, int height)
    {
        Check(vkDeviceWaitIdle(_device), "vkDeviceWaitIdle");
        SurfaceCapabilities capabilities;
        Check(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_physical, _surface, &capabilities), "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        if (capabilities.MaxWidth == 0 || capabilities.MaxHeight == 0) return false;
        uint w = Math.Clamp((uint) width, capabilities.MinWidth, capabilities.MaxWidth);
        uint h = Math.Clamp((uint) height, capabilities.MinHeight, capabilities.MaxHeight);

        uint count = 0;
        vkGetPhysicalDeviceSurfaceFormatsKHR(_physical, _surface, &count, null);
        var formats = new SurfaceFormat[count];
        fixed (SurfaceFormat* f = formats) vkGetPhysicalDeviceSurfaceFormatsKHR(_physical, _surface, &count, f);
        // The resolved frame's bytes as they are (B8G8R8A8, sRGB-encoded) where the surface takes that order; an sRGB
        // format otherwise, which a blit converts into.
        SurfaceFormat chosen = Array.Find(formats, f => f.Format == FormatB8G8R8A8Srgb && f.ColorSpace == 0)
            is { Format: not 0 } exact ? exact
            : Array.Find(formats, f => f.Format == FormatB8G8R8A8Unorm && f.ColorSpace == 0) is { Format: not 0 } unorm ? unorm
            : Array.Find(formats, f => f.Format == FormatR8G8B8A8Srgb && f.ColorSpace == 0) is { Format: not 0 } rgba ? rgba
            : throw new InvalidOperationException("The window takes none of the 8-bit sRGB formats");

        vkGetPhysicalDeviceSurfacePresentModesKHR(_physical, _surface, &count, null);
        var modes = new int[count];
        fixed (int* m = modes) vkGetPhysicalDeviceSurfacePresentModesKHR(_physical, _surface, &count, m);
        int mode = _vsync ? PresentFifo
            : Array.IndexOf(modes, PresentMailbox) >= 0 ? PresentMailbox
            : Array.IndexOf(modes, PresentImmediate) >= 0 ? PresentImmediate : PresentFifo;

        uint images = Math.Max(capabilities.MinImageCount, 2);
        if (capabilities.MaxImageCount != 0) images = Math.Min(images, capabilities.MaxImageCount);
        ulong old = _swapchain;
        var info = new SwapchainCreateInfo
        {
            SType = StSwapchainCreateInfoKhr, Surface = _surface, MinImageCount = images, ImageFormat = chosen.Format, ImageColorSpace = chosen.ColorSpace,
            ImageWidth = w, ImageHeight = h, ImageArrayLayers = 1, ImageUsage = ImageTransferDst, PreTransform = capabilities.CurrentTransform,
            CompositeAlpha = (capabilities.SupportedCompositeAlpha & 0x1) != 0 ? 0x1u /* OPAQUE */ : capabilities.SupportedCompositeAlpha & ~(capabilities.SupportedCompositeAlpha - 1),
            PresentMode = mode, Clipped = 1, OldSwapchain = old,
        };
        ulong swapchain;
        Check(vkCreateSwapchainKHR(_device, &info, null, &swapchain), "vkCreateSwapchainKHR");
        DestroySwapchain();
        if (old != 0) vkDestroySwapchainKHR(_device, old, null);
        _swapchain = swapchain;
        Check(vkGetSwapchainImagesKHR(_device, swapchain, &count, null), "vkGetSwapchainImagesKHR");
        _swapImages = new ulong[count];
        fixed (ulong* i = _swapImages) Check(vkGetSwapchainImagesKHR(_device, swapchain, &count, i), "vkGetSwapchainImagesKHR");
        _presentSemaphores = new ulong[count];
        var semaphoreInfo = new FlagsCreateInfo { SType = StSemaphoreCreateInfo };
        for (int s = 0; s < count; s++)
        {
            ulong semaphore;
            Check(vkCreateSemaphore(_device, &semaphoreInfo, null, &semaphore), "vkCreateSemaphore");
            _presentSemaphores[s] = semaphore;
        }
        (_swapFormat, _swapWidth, _swapHeight, _swapForWidth, _swapForHeight, _swapStale) = (chosen.Format, w, h, width, height, false);
        // Logged when it changes in more than size, not for every step of a window being resized.
        string described = FormattableString.Invariant($"{count} images, format {chosen.Format}, present mode {mode}");
        if (described != _swapDescribed) Log.Info(FormattableString.Invariant($"Swap chain: {w}x{h}, {described}"));
        _swapDescribed = described;
        return true;
    }

    // The semaphores and image list of the swap chain, not the swap chain itself (a new one is made from it).
    private void DestroySwapchain()
    {
        foreach (ulong semaphore in _presentSemaphores) vkDestroySemaphore(_device, semaphore, null);
        _presentSemaphores = [];
        _swapImages = [];
    }

    private void CopyToSwapImage(IntPtr commands, uint index, int width, int height)
    {
        ulong image = _swapImages[index];
        Barrier(commands, image, AspectColor, LayoutUndefined, LayoutTransferDst, PipelineAllTransfer, 0, PipelineAllTransfer, AccessTransferWrite);
        uint w = Math.Min((uint) width, _swapWidth), h = Math.Min((uint) height, _swapHeight);
        if (_swapFormat is FormatB8G8R8A8Srgb or FormatB8G8R8A8Unorm)
        {
            var region = new ImageCopy
            {
                SrcSubresource = SubresourceLayers.Color, DstSubresource = SubresourceLayers.Color, Extent = new Extent3D { Width = w, Height = h, Depth = 1 },
            };
            vkCmdCopyImage(commands, _resolved.Handle, LayoutTransferSrc, image, LayoutTransferDst, 1, &region);
        }
        else
        {
            var blit = new ImageBlit
            {
                SrcSubresource = SubresourceLayers.Color, SrcOffset1 = new Offset3D { X = (int) w, Y = (int) h, Z = 1 },
                DstSubresource = SubresourceLayers.Color, DstOffset1 = new Offset3D { X = (int) w, Y = (int) h, Z = 1 },
            };
            vkCmdBlitImage(commands, _resolved.Handle, LayoutTransferSrc, image, LayoutTransferDst, 1, &blit, 0 /* NEAREST */);
        }
        Barrier(commands, image, AspectColor, LayoutTransferDst, LayoutPresentSrc, PipelineAllTransfer, AccessTransferWrite, PipelineBottomOfPipe, 0);
    }

    private void Present(uint index)
    {
        ulong swapchain = _swapchain, wait = _presentSemaphores[index];
        var info = new PresentInfo
        {
            SType = StPresentInfoKhr, WaitSemaphoreCount = 1, WaitSemaphores = &wait, SwapchainCount = 1, Swapchains = &swapchain, ImageIndices = &index,
        };
        int result = vkQueuePresentKHR(_queue, &info);
        if (result is OutOfDate or Suboptimal) _swapStale = true;
        else Check(result, "vkQueuePresentKHR");
    }

    // Reading back

    public byte[] ReadPixels()
    {
        if (!_drawn) throw new InvalidOperationException("No frame has been drawn yet");
        Check(vkDeviceWaitIdle(_device), "vkDeviceWaitIdle");
        int width = Width, height = Height;
        Buffer readback = CreateBuffer((ulong) (width * height * 4), BufferTransferDst, MemoryHostVisible | MemoryHostCoherent);
        try
        {
            Submit(commands =>
            {
                var region = new BufferImageCopy
                {
                    ImageSubresource = SubresourceLayers.Color, ImageExtent = new Extent3D { Width = (uint) width, Height = (uint) height, Depth = 1 },
                };
                vkCmdCopyImageToBuffer(commands, _resolved.Handle, _resolvedLayout, readback.Handle, 1, &region);
            });
            var pixels = new byte[width * height * 4];
            new ReadOnlySpan<byte>(readback.Mapped, pixels.Length).CopyTo(pixels);
            // BGRA to RGBA.
            for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            return pixels;
        }
        finally
        {
            Destroy(ref readback);
        }
    }

    public void Dispose()
    {
        if (_device == IntPtr.Zero) return;
        vkDeviceWaitIdle(_device);
        Destroy(ref _multisample);
        Destroy(ref _depth);
        Destroy(ref _resolved);
        DestroySwapchain();
        if (_swapchain != 0) vkDestroySwapchainKHR(_device, _swapchain, null);
        for (int i = 0; i < FramesInFlight; i++)
        {
            ref Frame frame = ref _frames[i];
            Destroy(ref frame.Uniforms);
            Destroy(ref frame.Overlay);
            Destroy(ref frame.Staging);
            vkDestroyFence(_device, frame.Fence, null);
            vkDestroySemaphore(_device, frame.Acquired, null);
        }
        foreach (var (vertices, indices, _) in _meshes)
        {
            Buffer v = vertices, i = indices;
            Destroy(ref v);
            Destroy(ref i);
        }
        _meshes.Clear();
        Image atlas = _atlasImage;
        Destroy(ref atlas);
        foreach (ulong pipeline in new[] { _opaque, _depthOnly, _translucent, _overlay }) vkDestroyPipeline(_device, pipeline, null);
        if (_queries != 0) vkDestroyQueryPool(_device, _queries, null);
        vkDestroySampler(_device, _sampler, null);
        vkDestroyDescriptorPool(_device, _descriptorPool, null);
        vkDestroyPipelineLayout(_device, _pipelineLayout, null);
        vkDestroyDescriptorSetLayout(_device, _setLayout, null);
        vkDestroyCommandPool(_device, _commandPool, null);
        vkDestroyDevice(_device, null);
        if (_surface != 0) vkDestroySurfaceKHR(_instance, _surface, null);
        if (_messenger != 0)
        {
            using var strings = new NativeStrings();
            var destroy = (delegate* unmanaged<IntPtr, ulong, void*, void>) vkGetInstanceProcAddr(_instance, strings.Add("vkDestroyDebugUtilsMessengerEXT"));
            if (destroy != null) destroy(_instance, _messenger, null);
        }
        vkDestroyInstance(_instance, null);
    }

    private static void FreeCommandBuffer(IntPtr device, ulong pool, IntPtr commands) => vkFreeCommandBuffers(device, pool, 1, &commands);

    // Uploads wait for the next frame, which copies them in before it draws: the overlay is laid out (and its
    // glyphs added) before each frame is drawn.
    private sealed class VulkanAtlas(VulkanRenderer renderer) : IOverlayAtlas
    {
        public int Size => OverlayAtlas.Size;

        public void Upload(int x, int y, int width, int height, ReadOnlySpan<byte> coverage) =>
            renderer._pendingAtlas.Add((x, y, width, height, coverage.ToArray()));
    }

    // UTF-8 copies of strings for Vulkan to read, freed together.
    private sealed class NativeStrings : IDisposable
    {
        private readonly List<IntPtr> _strings = [];

        public byte* Add(string text)
        {
            IntPtr p = Marshal.StringToCoTaskMemUTF8(text);
            _strings.Add(p);
            return (byte*) p;
        }

        public void Dispose()
        {
            foreach (IntPtr p in _strings) Marshal.FreeCoTaskMem(p);
        }
    }
}
