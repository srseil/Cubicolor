using System;
using System.Runtime.InteropServices;
using Cubicolor.Render;

namespace Cubicolor.Platform.Vulkan;

// The part of Vulkan 1.3 the renderer uses, as the loader (libvulkan.so.1) exports it, and the structures it
// passes, laid out as on 64-bit Linux (sizes checked against vulkan_core.h; LinuxPlatformTests checks them too).
// Non-dispatchable handles are 64-bit integers, dispatchable ones pointers.
internal static unsafe partial class Vk
{
    public const string Library = "libvulkan.so.1";
    public const uint ApiVersion13 = 1u << 22 | 3u << 12;

    // VkResult
    public const int Success = 0, NotReady = 1, Timeout = 2, Incomplete = 5, Suboptimal = 1000001003, OutOfDate = -1000001004, ErrorDeviceLost = -4;

    // VkStructureType
    public const int StApplicationInfo = 0, StInstanceCreateInfo = 1, StDeviceQueueCreateInfo = 2, StDeviceCreateInfo = 3,
        StMemoryAllocateInfo = 5, StFenceCreateInfo = 8, StSemaphoreCreateInfo = 9, StQueryPoolCreateInfo = 11, StBufferCreateInfo = 12,
        StImageCreateInfo = 14, StImageViewCreateInfo = 15, StShaderModuleCreateInfo = 16, StPipelineShaderStageCreateInfo = 18,
        StPipelineVertexInputStateCreateInfo = 19, StPipelineInputAssemblyStateCreateInfo = 20, StPipelineViewportStateCreateInfo = 22,
        StPipelineRasterizationStateCreateInfo = 23, StPipelineMultisampleStateCreateInfo = 24, StPipelineDepthStencilStateCreateInfo = 25,
        StPipelineColorBlendStateCreateInfo = 26, StPipelineDynamicStateCreateInfo = 27, StGraphicsPipelineCreateInfo = 28,
        StPipelineLayoutCreateInfo = 30, StSamplerCreateInfo = 31, StDescriptorSetLayoutCreateInfo = 32, StDescriptorPoolCreateInfo = 33,
        StDescriptorSetAllocateInfo = 34, StWriteDescriptorSet = 35, StCommandPoolCreateInfo = 39, StCommandBufferAllocateInfo = 40,
        StCommandBufferBeginInfo = 42, StPhysicalDeviceVulkan13Features = 53, StPhysicalDeviceFeatures2 = 1000059000,
        StRenderingInfo = 1000044000, StRenderingAttachmentInfo = 1000044001, StPipelineRenderingCreateInfo = 1000044002,
        StImageMemoryBarrier2 = 1000314002, StDependencyInfo = 1000314003, StSubmitInfo2 = 1000314004, StSemaphoreSubmitInfo = 1000314005,
        StCommandBufferSubmitInfo = 1000314006, StSwapchainCreateInfoKhr = 1000001000, StPresentInfoKhr = 1000001001,
        StXlibSurfaceCreateInfoKhr = 1000004000, StDebugUtilsMessengerCreateInfoExt = 1000128004;

    // VkFormat
    public const int FormatUndefined = 0, FormatR8Unorm = 9, FormatR8G8B8A8Unorm = 37, FormatR8G8B8A8Srgb = 43, FormatB8G8R8A8Unorm = 44,
        FormatB8G8R8A8Srgb = 50, FormatR32G32Sfloat = 103, FormatR32G32B32Sfloat = 106, FormatR32G32B32A32Sfloat = 109, FormatD32Sfloat = 126;

    // VkImageLayout
    public const int LayoutUndefined = 0, LayoutColorAttachment = 2, LayoutDepthAttachment = 3, LayoutShaderReadOnly = 5, LayoutTransferSrc = 6,
        LayoutTransferDst = 7, LayoutPresentSrc = 1000001002;

    // VkImageUsageFlags, VkBufferUsageFlags
    public const uint ImageTransferSrc = 0x1, ImageTransferDst = 0x2, ImageSampled = 0x4, ImageColorAttachment = 0x10,
        ImageDepthStencilAttachment = 0x20, ImageTransientAttachment = 0x40;
    public const uint BufferTransferSrc = 0x1, BufferTransferDst = 0x2, BufferUniform = 0x10, BufferIndex = 0x40, BufferVertex = 0x80;

    // VkMemoryPropertyFlags
    public const uint MemoryDeviceLocal = 0x1, MemoryHostVisible = 0x2, MemoryHostCoherent = 0x4, MemoryLazilyAllocated = 0x10;

    // VkImageAspectFlags, VkShaderStageFlags, VkQueueFlags
    public const uint AspectColor = 0x1, AspectDepth = 0x2;
    public const uint StageVertex = 0x1, StageFragment = 0x10;
    public const uint QueueGraphics = 0x1;

    // VkPipelineStageFlags2, VkAccessFlags2
    public const ulong PipelineTopOfPipe = 0x1, PipelineEarlyFragmentTests = 0x100, PipelineLateFragmentTests = 0x200,
        PipelineColorAttachmentOutput = 0x400, PipelineFragmentShader = 0x80, PipelineAllTransfer = 0x1000, PipelineBottomOfPipe = 0x2000,
        PipelineCopy = 0x100000000, PipelineResolve = 0x200000000, PipelineBlit = 0x400000000, PipelineClear = 0x800000000,
        PipelineAllCommands = 0x10000;
    public const ulong AccessShaderRead = 0x20, AccessColorAttachmentRead = 0x80, AccessColorAttachmentWrite = 0x100,
        AccessDepthStencilAttachmentRead = 0x200, AccessDepthStencilAttachmentWrite = 0x400, AccessTransferRead = 0x800,
        AccessTransferWrite = 0x1000, AccessHostRead = 0x2000;

    // VkDescriptorType, VkPrimitiveTopology, VkCompareOp, VkBlendFactor, VkDynamicState, VkPresentModeKHR
    public const int DescriptorCombinedImageSampler = 1, DescriptorUniformBuffer = 6;
    public const int TriangleList = 3;
    public const int CompareNever = 0, CompareLessOrEqual = 3, CompareAlways = 7;
    public const int BlendZero = 0, BlendOne = 1, BlendSrcAlpha = 6, BlendOneMinusSrcAlpha = 7;
    public const int DynamicViewport = 0, DynamicScissor = 1;
    public const int PresentImmediate = 0, PresentMailbox = 1, PresentFifo = 2;

    // VkPhysicalDeviceType
    public const int DeviceOther = 0, DeviceIntegrated = 1, DeviceDiscrete = 2, DeviceVirtual = 3, DeviceCpu = 4;

    public static void Check(int result, string what)
    {
        if (result == ErrorDeviceLost) throw new RendererLostException($"{what} failed: the device was lost");
        if (result < 0) throw new InvalidOperationException($"{what} failed: VkResult {result}");
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ApplicationInfo
    {
        public int SType;
        public void* Next;
        public byte* ApplicationName;
        public uint ApplicationVersion;
        public byte* EngineName;
        public uint EngineVersion, ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InstanceCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public ApplicationInfo* ApplicationInfo;
        public uint EnabledLayerCount;
        public byte** EnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** EnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceQueueCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, QueueFamilyIndex, QueueCount;
        public float* QueuePriorities;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, QueueCreateInfoCount;
        public DeviceQueueCreateInfo* QueueCreateInfos;
        public uint EnabledLayerCount;
        public byte** EnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** EnabledExtensionNames;
        public void* EnabledFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PhysicalDeviceVulkan13Features
    {
        public int SType;
        public void* Next;
        public uint RobustImageAccess, InlineUniformBlock, DescriptorBindingInlineUniformBlockUpdateAfterBind, PipelineCreationCacheControl,
            PrivateData, ShaderDemoteToHelperInvocation, ShaderTerminateInvocation, SubgroupSizeControl, ComputeFullSubgroups, Synchronization2,
            TextureCompressionAstcHdr, ShaderZeroInitializeWorkgroupMemory, DynamicRendering, ShaderIntegerDotProduct, Maintenance4;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PhysicalDeviceFeatures2
    {
        public int SType;
        public void* Next;
        public fixed uint Features[55];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct QueueFamilyProperties
    {
        public uint QueueFlags, QueueCount, TimestampValidBits;
        public uint GranularityWidth, GranularityHeight, GranularityDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryRequirements
    {
        public ulong Size, Alignment;
        public uint MemoryTypeBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BufferCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public ulong Size;
        public uint Usage, SharingMode, QueueFamilyIndexCount;
        public uint* QueueFamilyIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryAllocateInfo
    {
        public int SType;
        public void* Next;
        public ulong AllocationSize;
        public uint MemoryTypeIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Extent3D { public uint Width, Height, Depth; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Offset3D { public int X, Y, Z; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public int ImageType, Format;
        public Extent3D Extent;
        public uint MipLevels, ArrayLayers, Samples;
        public int Tiling;
        public uint Usage, SharingMode, QueueFamilyIndexCount;
        public uint* QueueFamilyIndices;
        public int InitialLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SubresourceRange
    {
        public uint AspectMask, BaseMipLevel, LevelCount, BaseArrayLayer, LayerCount;
        public static SubresourceRange Of(uint aspect) => new() { AspectMask = aspect, LevelCount = 1, LayerCount = 1 };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SubresourceLayers
    {
        public uint AspectMask, MipLevel, BaseArrayLayer, LayerCount;
        public static readonly SubresourceLayers Color = new() { AspectMask = AspectColor, LayerCount = 1 };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageViewCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public ulong Image;
        public int ViewType, Format;
        public int R, G, B, A;   // VkComponentMapping, identity when zero
        public SubresourceRange SubresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SamplerCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public int MagFilter, MinFilter, MipmapMode, AddressModeU, AddressModeV, AddressModeW;
        public float MipLodBias;
        public uint AnisotropyEnable;
        public float MaxAnisotropy;
        public uint CompareEnable;
        public int CompareOp;
        public float MinLod, MaxLod;
        public int BorderColor;
        public uint UnnormalizedCoordinates;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ShaderModuleCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public nuint CodeSize;
        public uint* Code;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorSetLayoutBinding
    {
        public uint Binding;
        public int DescriptorType;
        public uint DescriptorCount, StageFlags;
        public ulong* ImmutableSamplers;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorSetLayoutCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, BindingCount;
        public DescriptorSetLayoutBinding* Bindings;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PushConstantRange { public uint StageFlags, Offset, Size; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineLayoutCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, SetLayoutCount;
        public ulong* SetLayouts;
        public uint PushConstantRangeCount;
        public PushConstantRange* PushConstantRanges;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorPoolSize { public int Type; public uint DescriptorCount; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorPoolCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, MaxSets, PoolSizeCount;
        public DescriptorPoolSize* PoolSizes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorSetAllocateInfo
    {
        public int SType;
        public void* Next;
        public ulong DescriptorPool;
        public uint DescriptorSetCount;
        public ulong* SetLayouts;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorBufferInfo { public ulong Buffer, Offset, Range; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorImageInfo
    {
        public ulong Sampler, ImageView;
        public int ImageLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WriteDescriptorSet
    {
        public int SType;
        public void* Next;
        public ulong DstSet;
        public uint DstBinding, DstArrayElement, DescriptorCount;
        public int DescriptorType;
        public DescriptorImageInfo* ImageInfo;
        public DescriptorBufferInfo* BufferInfo;
        public ulong* TexelBufferView;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineShaderStageCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, Stage;
        public ulong Module;
        public byte* Name;
        public void* SpecializationInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VertexInputBindingDescription { public uint Binding, Stride; public int InputRate; }

    [StructLayout(LayoutKind.Sequential)]
    public struct VertexInputAttributeDescription { public uint Location, Binding; public int Format; public uint Offset; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineVertexInputStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, VertexBindingDescriptionCount;
        public VertexInputBindingDescription* VertexBindingDescriptions;
        public uint VertexAttributeDescriptionCount;
        public VertexInputAttributeDescription* VertexAttributeDescriptions;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineInputAssemblyStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public int Topology;
        public uint PrimitiveRestartEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineViewportStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, ViewportCount;
        public Viewport* Viewports;
        public uint ScissorCount;
        public Rect2D* Scissors;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineRasterizationStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, DepthClampEnable, RasterizerDiscardEnable;
        public int PolygonMode;
        public uint CullMode;
        public int FrontFace;
        public uint DepthBiasEnable;
        public float DepthBiasConstantFactor, DepthBiasClamp, DepthBiasSlopeFactor, LineWidth;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineMultisampleStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, RasterizationSamples, SampleShadingEnable;
        public float MinSampleShading;
        public uint* SampleMask;
        public uint AlphaToCoverageEnable, AlphaToOneEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StencilOpState
    {
        public int FailOp, PassOp, DepthFailOp, CompareOp;
        public uint CompareMask, WriteMask, Reference;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineDepthStencilStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, DepthTestEnable, DepthWriteEnable;
        public int DepthCompareOp;
        public uint DepthBoundsTestEnable, StencilTestEnable;
        public StencilOpState Front, Back;
        public float MinDepthBounds, MaxDepthBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineColorBlendAttachmentState
    {
        public uint BlendEnable;
        public int SrcColorBlendFactor, DstColorBlendFactor, ColorBlendOp, SrcAlphaBlendFactor, DstAlphaBlendFactor, AlphaBlendOp;
        public uint ColorWriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineColorBlendStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, LogicOpEnable;
        public int LogicOp;
        public uint AttachmentCount;
        public PipelineColorBlendAttachmentState* Attachments;
        public fixed float BlendConstants[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineDynamicStateCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, DynamicStateCount;
        public int* DynamicStates;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineRenderingCreateInfo
    {
        public int SType;
        public void* Next;
        public uint ViewMask, ColorAttachmentCount;
        public int* ColorAttachmentFormats;
        public int DepthAttachmentFormat, StencilAttachmentFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GraphicsPipelineCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, StageCount;
        public PipelineShaderStageCreateInfo* Stages;
        public PipelineVertexInputStateCreateInfo* VertexInputState;
        public PipelineInputAssemblyStateCreateInfo* InputAssemblyState;
        public void* TessellationState;
        public PipelineViewportStateCreateInfo* ViewportState;
        public PipelineRasterizationStateCreateInfo* RasterizationState;
        public PipelineMultisampleStateCreateInfo* MultisampleState;
        public PipelineDepthStencilStateCreateInfo* DepthStencilState;
        public PipelineColorBlendStateCreateInfo* ColorBlendState;
        public PipelineDynamicStateCreateInfo* DynamicState;
        public ulong Layout, RenderPass;
        public uint Subpass;
        public ulong BasePipelineHandle;
        public int BasePipelineIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CommandPoolCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, QueueFamilyIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CommandBufferAllocateInfo
    {
        public int SType;
        public void* Next;
        public ulong CommandPool;
        public int Level;
        public uint CommandBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CommandBufferBeginInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public void* InheritanceInfo;
    }

    // VkFenceCreateInfo and VkSemaphoreCreateInfo, which are the same shape.
    [StructLayout(LayoutKind.Sequential)]
    public struct FlagsCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct QueryPoolCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public int QueryType;
        public uint QueryCount, PipelineStatistics;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageMemoryBarrier2
    {
        public int SType;
        public void* Next;
        public ulong SrcStageMask, SrcAccessMask, DstStageMask, DstAccessMask;
        public int OldLayout, NewLayout;
        public uint SrcQueueFamilyIndex, DstQueueFamilyIndex;
        public ulong Image;
        public SubresourceRange SubresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DependencyInfo
    {
        public int SType;
        public void* Next;
        public uint DependencyFlags, MemoryBarrierCount;
        public void* MemoryBarriers;
        public uint BufferMemoryBarrierCount;
        public void* BufferMemoryBarriers;
        public uint ImageMemoryBarrierCount;
        public ImageMemoryBarrier2* ImageMemoryBarriers;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ClearValue
    {
        // Colour as four floats, or depth then stencil.
        public float R, G, B, A;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderingAttachmentInfo
    {
        public int SType;
        public void* Next;
        public ulong ImageView;
        public int ImageLayout;
        public uint ResolveMode;
        public ulong ResolveImageView;
        public int ResolveImageLayout, LoadOp, StoreOp;
        public ClearValue ClearValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect2D { public int X, Y; public uint Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderingInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public Rect2D RenderArea;
        public uint LayerCount, ViewMask, ColorAttachmentCount;
        public RenderingAttachmentInfo* ColorAttachments;
        public RenderingAttachmentInfo* DepthAttachment;
        public RenderingAttachmentInfo* StencilAttachment;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Viewport { public float X, Y, Width, Height, MinDepth, MaxDepth; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BufferImageCopy
    {
        public ulong BufferOffset;
        public uint BufferRowLength, BufferImageHeight;
        public SubresourceLayers ImageSubresource;
        public Offset3D ImageOffset;
        public Extent3D ImageExtent;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageCopy
    {
        public SubresourceLayers SrcSubresource;
        public Offset3D SrcOffset;
        public SubresourceLayers DstSubresource;
        public Offset3D DstOffset;
        public Extent3D Extent;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageBlit
    {
        public SubresourceLayers SrcSubresource;
        public Offset3D SrcOffset0, SrcOffset1;
        public SubresourceLayers DstSubresource;
        public Offset3D DstOffset0, DstOffset1;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SemaphoreSubmitInfo
    {
        public int SType;
        public void* Next;
        public ulong Semaphore, Value, StageMask;
        public uint DeviceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CommandBufferSubmitInfo
    {
        public int SType;
        public void* Next;
        public IntPtr CommandBuffer;
        public uint DeviceMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SubmitInfo2
    {
        public int SType;
        public void* Next;
        public uint Flags, WaitSemaphoreInfoCount;
        public SemaphoreSubmitInfo* WaitSemaphoreInfos;
        public uint CommandBufferInfoCount;
        public CommandBufferSubmitInfo* CommandBufferInfos;
        public uint SignalSemaphoreInfoCount;
        public SemaphoreSubmitInfo* SignalSemaphoreInfos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XlibSurfaceCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public IntPtr Display;
        public ulong Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SurfaceCapabilities
    {
        public uint MinImageCount, MaxImageCount;
        public uint CurrentWidth, CurrentHeight, MinWidth, MinHeight, MaxWidth, MaxHeight;
        public uint MaxImageArrayLayers, SupportedTransforms, CurrentTransform, SupportedCompositeAlpha, SupportedUsageFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SurfaceFormat { public int Format, ColorSpace; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SwapchainCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags;
        public ulong Surface;
        public uint MinImageCount;
        public int ImageFormat, ImageColorSpace;
        public uint ImageWidth, ImageHeight, ImageArrayLayers, ImageUsage, ImageSharingMode, QueueFamilyIndexCount;
        public uint* QueueFamilyIndices;
        public uint PreTransform, CompositeAlpha;
        public int PresentMode;
        public uint Clipped;
        public ulong OldSwapchain;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PresentInfo
    {
        public int SType;
        public void* Next;
        public uint WaitSemaphoreCount;
        public ulong* WaitSemaphores;
        public uint SwapchainCount;
        public ulong* Swapchains;
        public uint* ImageIndices;
        public int* Results;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DebugUtilsMessengerCreateInfo
    {
        public int SType;
        public void* Next;
        public uint Flags, MessageSeverity, MessageType;
        public delegate* unmanaged<uint, uint, byte*, void*, uint> UserCallback;
        public void* UserData;
    }

    // Instance and device

    [LibraryImport(Library)] public static partial int vkCreateInstance(InstanceCreateInfo* info, void* allocator, IntPtr* instance);
    [LibraryImport(Library)] public static partial void vkDestroyInstance(IntPtr instance, void* allocator);
    [LibraryImport(Library)] public static partial IntPtr vkGetInstanceProcAddr(IntPtr instance, byte* name);
    [LibraryImport(Library)] public static partial int vkEnumerateInstanceLayerProperties(uint* count, byte* properties);
    [LibraryImport(Library)] public static partial int vkEnumerateInstanceVersion(uint* version);
    [LibraryImport(Library)] public static partial int vkEnumeratePhysicalDevices(IntPtr instance, uint* count, IntPtr* devices);
    [LibraryImport(Library)] public static partial void vkGetPhysicalDeviceProperties(IntPtr device, byte* properties);
    [LibraryImport(Library)] public static partial void vkGetPhysicalDeviceFeatures2(IntPtr device, PhysicalDeviceFeatures2* features);
    [LibraryImport(Library)] public static partial void vkGetPhysicalDeviceMemoryProperties(IntPtr device, byte* properties);
    [LibraryImport(Library)] public static partial void vkGetPhysicalDeviceQueueFamilyProperties(IntPtr device, uint* count, QueueFamilyProperties* properties);
    [LibraryImport(Library)] public static partial int vkCreateDevice(IntPtr physical, DeviceCreateInfo* info, void* allocator, IntPtr* device);
    [LibraryImport(Library)] public static partial void vkDestroyDevice(IntPtr device, void* allocator);
    [LibraryImport(Library)] public static partial void vkGetDeviceQueue(IntPtr device, uint family, uint index, IntPtr* queue);
    [LibraryImport(Library)] public static partial int vkDeviceWaitIdle(IntPtr device);

    // Memory, buffers and images

    [LibraryImport(Library)] public static partial int vkAllocateMemory(IntPtr device, MemoryAllocateInfo* info, void* allocator, ulong* memory);
    [LibraryImport(Library)] public static partial void vkFreeMemory(IntPtr device, ulong memory, void* allocator);
    [LibraryImport(Library)] public static partial int vkMapMemory(IntPtr device, ulong memory, ulong offset, ulong size, uint flags, void** data);
    [LibraryImport(Library)] public static partial int vkCreateBuffer(IntPtr device, BufferCreateInfo* info, void* allocator, ulong* buffer);
    [LibraryImport(Library)] public static partial void vkDestroyBuffer(IntPtr device, ulong buffer, void* allocator);
    [LibraryImport(Library)] public static partial void vkGetBufferMemoryRequirements(IntPtr device, ulong buffer, MemoryRequirements* requirements);
    [LibraryImport(Library)] public static partial int vkBindBufferMemory(IntPtr device, ulong buffer, ulong memory, ulong offset);
    [LibraryImport(Library)] public static partial int vkCreateImage(IntPtr device, ImageCreateInfo* info, void* allocator, ulong* image);
    [LibraryImport(Library)] public static partial void vkDestroyImage(IntPtr device, ulong image, void* allocator);
    [LibraryImport(Library)] public static partial void vkGetImageMemoryRequirements(IntPtr device, ulong image, MemoryRequirements* requirements);
    [LibraryImport(Library)] public static partial int vkBindImageMemory(IntPtr device, ulong image, ulong memory, ulong offset);
    [LibraryImport(Library)] public static partial int vkCreateImageView(IntPtr device, ImageViewCreateInfo* info, void* allocator, ulong* view);
    [LibraryImport(Library)] public static partial void vkDestroyImageView(IntPtr device, ulong view, void* allocator);
    [LibraryImport(Library)] public static partial int vkCreateSampler(IntPtr device, SamplerCreateInfo* info, void* allocator, ulong* sampler);
    [LibraryImport(Library)] public static partial void vkDestroySampler(IntPtr device, ulong sampler, void* allocator);

    // Pipelines and descriptors

    [LibraryImport(Library)] public static partial int vkCreateShaderModule(IntPtr device, ShaderModuleCreateInfo* info, void* allocator, ulong* module);
    [LibraryImport(Library)] public static partial void vkDestroyShaderModule(IntPtr device, ulong module, void* allocator);
    [LibraryImport(Library)] public static partial int vkCreateDescriptorSetLayout(IntPtr device, DescriptorSetLayoutCreateInfo* info, void* allocator, ulong* layout);
    [LibraryImport(Library)] public static partial void vkDestroyDescriptorSetLayout(IntPtr device, ulong layout, void* allocator);
    [LibraryImport(Library)] public static partial int vkCreatePipelineLayout(IntPtr device, PipelineLayoutCreateInfo* info, void* allocator, ulong* layout);
    [LibraryImport(Library)] public static partial void vkDestroyPipelineLayout(IntPtr device, ulong layout, void* allocator);
    [LibraryImport(Library)] public static partial int vkCreateGraphicsPipelines(IntPtr device, ulong cache, uint count, GraphicsPipelineCreateInfo* infos, void* allocator, ulong* pipelines);
    [LibraryImport(Library)] public static partial void vkDestroyPipeline(IntPtr device, ulong pipeline, void* allocator);
    [LibraryImport(Library)] public static partial int vkCreateDescriptorPool(IntPtr device, DescriptorPoolCreateInfo* info, void* allocator, ulong* pool);
    [LibraryImport(Library)] public static partial void vkDestroyDescriptorPool(IntPtr device, ulong pool, void* allocator);
    [LibraryImport(Library)] public static partial int vkAllocateDescriptorSets(IntPtr device, DescriptorSetAllocateInfo* info, ulong* sets);
    [LibraryImport(Library)] public static partial void vkUpdateDescriptorSets(IntPtr device, uint writeCount, WriteDescriptorSet* writes, uint copyCount, void* copies);

    // Commands and synchronisation

    [LibraryImport(Library)] public static partial int vkCreateCommandPool(IntPtr device, CommandPoolCreateInfo* info, void* allocator, ulong* pool);
    [LibraryImport(Library)] public static partial void vkDestroyCommandPool(IntPtr device, ulong pool, void* allocator);
    [LibraryImport(Library)] public static partial int vkAllocateCommandBuffers(IntPtr device, CommandBufferAllocateInfo* info, IntPtr* buffers);
    [LibraryImport(Library)] public static partial void vkFreeCommandBuffers(IntPtr device, ulong pool, uint count, IntPtr* buffers);
    [LibraryImport(Library)] public static partial int vkBeginCommandBuffer(IntPtr buffer, CommandBufferBeginInfo* info);
    [LibraryImport(Library)] public static partial int vkEndCommandBuffer(IntPtr buffer);
    [LibraryImport(Library)] public static partial int vkResetCommandBuffer(IntPtr buffer, uint flags);
    [LibraryImport(Library)] public static partial int vkCreateFence(IntPtr device, FlagsCreateInfo* info, void* allocator, ulong* fence);
    [LibraryImport(Library)] public static partial void vkDestroyFence(IntPtr device, ulong fence, void* allocator);
    [LibraryImport(Library)] public static partial int vkWaitForFences(IntPtr device, uint count, ulong* fences, uint waitAll, ulong timeout);
    [LibraryImport(Library)] public static partial int vkResetFences(IntPtr device, uint count, ulong* fences);
    [LibraryImport(Library)] public static partial int vkCreateSemaphore(IntPtr device, FlagsCreateInfo* info, void* allocator, ulong* semaphore);
    [LibraryImport(Library)] public static partial void vkDestroySemaphore(IntPtr device, ulong semaphore, void* allocator);
    [LibraryImport(Library)] public static partial int vkQueueSubmit2(IntPtr queue, uint count, SubmitInfo2* submits, ulong fence);
    [LibraryImport(Library)] public static partial int vkCreateQueryPool(IntPtr device, QueryPoolCreateInfo* info, void* allocator, ulong* pool);
    [LibraryImport(Library)] public static partial void vkDestroyQueryPool(IntPtr device, ulong pool, void* allocator);
    [LibraryImport(Library)] public static partial int vkGetQueryPoolResults(IntPtr device, ulong pool, uint first, uint count, nuint size, void* data, ulong stride, uint flags);

    [LibraryImport(Library)] public static partial void vkCmdPipelineBarrier2(IntPtr buffer, DependencyInfo* info);
    [LibraryImport(Library)] public static partial void vkCmdBeginRendering(IntPtr buffer, RenderingInfo* info);
    [LibraryImport(Library)] public static partial void vkCmdEndRendering(IntPtr buffer);
    [LibraryImport(Library)] public static partial void vkCmdBindPipeline(IntPtr buffer, int bindPoint, ulong pipeline);
    [LibraryImport(Library)] public static partial void vkCmdBindDescriptorSets(IntPtr buffer, int bindPoint, ulong layout, uint firstSet, uint count, ulong* sets, uint dynamicCount, uint* dynamicOffsets);
    [LibraryImport(Library)] public static partial void vkCmdPushConstants(IntPtr buffer, ulong layout, uint stages, uint offset, uint size, void* values);
    [LibraryImport(Library)] public static partial void vkCmdBindVertexBuffers(IntPtr buffer, uint first, uint count, ulong* buffers, ulong* offsets);
    [LibraryImport(Library)] public static partial void vkCmdBindIndexBuffer(IntPtr buffer, ulong indexBuffer, ulong offset, int indexType);
    [LibraryImport(Library)] public static partial void vkCmdSetViewport(IntPtr buffer, uint first, uint count, Viewport* viewports);
    [LibraryImport(Library)] public static partial void vkCmdSetScissor(IntPtr buffer, uint first, uint count, Rect2D* scissors);
    [LibraryImport(Library)] public static partial void vkCmdDraw(IntPtr buffer, uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);
    [LibraryImport(Library)] public static partial void vkCmdDrawIndexed(IntPtr buffer, uint indexCount, uint instanceCount, uint firstIndex, int vertexOffset, uint firstInstance);
    [LibraryImport(Library)] public static partial void vkCmdCopyBuffer(IntPtr buffer, ulong src, ulong dst, uint count, ulong* regions);
    [LibraryImport(Library)] public static partial void vkCmdCopyBufferToImage(IntPtr buffer, ulong src, ulong image, int layout, uint count, BufferImageCopy* regions);
    [LibraryImport(Library)] public static partial void vkCmdCopyImageToBuffer(IntPtr buffer, ulong image, int layout, ulong dst, uint count, BufferImageCopy* regions);
    [LibraryImport(Library)] public static partial void vkCmdCopyImage(IntPtr buffer, ulong src, int srcLayout, ulong dst, int dstLayout, uint count, ImageCopy* regions);
    [LibraryImport(Library)] public static partial void vkCmdBlitImage(IntPtr buffer, ulong src, int srcLayout, ulong dst, int dstLayout, uint count, ImageBlit* regions, int filter);
    [LibraryImport(Library)] public static partial void vkCmdClearColorImage(IntPtr buffer, ulong image, int layout, ClearValue* color, uint count, SubresourceRange* ranges);
    [LibraryImport(Library)] public static partial void vkCmdResetQueryPool(IntPtr buffer, ulong pool, uint first, uint count);
    [LibraryImport(Library)] public static partial void vkCmdWriteTimestamp2(IntPtr buffer, ulong stage, ulong pool, uint query);

    // Window surfaces and swap chains

    [LibraryImport(Library)] public static partial int vkCreateXlibSurfaceKHR(IntPtr instance, XlibSurfaceCreateInfo* info, void* allocator, ulong* surface);
    [LibraryImport(Library)] public static partial void vkDestroySurfaceKHR(IntPtr instance, ulong surface, void* allocator);
    [LibraryImport(Library)] public static partial int vkGetPhysicalDeviceSurfaceSupportKHR(IntPtr device, uint family, ulong surface, uint* supported);
    [LibraryImport(Library)] public static partial int vkGetPhysicalDeviceSurfaceCapabilitiesKHR(IntPtr device, ulong surface, SurfaceCapabilities* capabilities);
    [LibraryImport(Library)] public static partial int vkGetPhysicalDeviceSurfaceFormatsKHR(IntPtr device, ulong surface, uint* count, SurfaceFormat* formats);
    [LibraryImport(Library)] public static partial int vkGetPhysicalDeviceSurfacePresentModesKHR(IntPtr device, ulong surface, uint* count, int* modes);
    [LibraryImport(Library)] public static partial int vkCreateSwapchainKHR(IntPtr device, SwapchainCreateInfo* info, void* allocator, ulong* swapchain);
    [LibraryImport(Library)] public static partial void vkDestroySwapchainKHR(IntPtr device, ulong swapchain, void* allocator);
    [LibraryImport(Library)] public static partial int vkGetSwapchainImagesKHR(IntPtr device, ulong swapchain, uint* count, ulong* images);
    [LibraryImport(Library)] public static partial int vkAcquireNextImageKHR(IntPtr device, ulong swapchain, ulong timeout, ulong semaphore, ulong fence, uint* index);
    [LibraryImport(Library)] public static partial int vkQueuePresentKHR(IntPtr queue, PresentInfo* info);
}
