using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VoiceShock.Services;

/// <summary>
/// Describes one physical Vulkan device (GPU) installed on the system.
/// </summary>
/// <param name="Index">The Vulkan physical device index. This index is passed to Whisper.net as <c>GpuDevice</c>.</param>
/// <param name="Name">The device name reported by the driver (e.g. "AMD Radeon RX 9070").</param>
/// <param name="Type">A human-readable classification: "Discrete", "Integrated", "CPU", "Virtual" or "Other".</param>
/// <param name="Vendor">The vendor name mapped from the Vulkan vendor ID (e.g. "AMD").</param>
/// <param name="MemoryMB">Total size of the device-local memory heaps in megabytes.</param>
public sealed record VulkanDeviceInfo(
    int Index,
    string Name,
    string Type,
    string Vendor,
    int MemoryMB);

/// <summary>
/// Enumerates the Vulkan physical devices actually installed on this machine
/// by creating a temporary Vulkan instance. Uses raw P/Invoke against the
/// Vulkan loader (libvulkan) so it has no managed-library dependencies.
/// </summary>
public static class VulkanDeviceEnumerator
{
    private static readonly Dictionary<uint, string> VendorNames = new()
    {
        [0x1002] = "AMD",
        [0x10DE] = "NVIDIA",
        [0x8086] = "Intel",
        [0x15AD] = "Qualcomm",
        [0x13B5] = "Samsung",
        [0x1023] = "Imagination",
        [0x106B] = "Imagination",
        [0x4E43] = "Nexus",
        [0x1AF1] = "Apple",
    };

    // Vulkan constants (from <vulkan/vulkan_core.h>).
    private const int VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO = 1;
    private const int VK_MAX_PHYSICAL_DEVICE_NAME_SIZE = 256;
    private const uint VK_MEMORY_HEAP_DEVICE_LOCAL_BIT = 0x1;

    // VkPhysicalDeviceType (from <vulkan/vulkan_core.h>).
    private const int VK_PHYSICAL_DEVICE_TYPE_OTHER = 0;
    private const int VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU = 1;
    private const int VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU = 2;
    private const int VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU = 3;
    private const int VK_PHYSICAL_DEVICE_TYPE_CPU = 4;

    // ---------------------------------------------------------------------
    //  Vulkan native interop
    //
    //  The struct layouts below match the ABI of libvulkan exactly. The
    //  total sizes were verified against the installed Vulkan headers
    //  (VkPhysicalDeviceProperties = 824 bytes,
    //   VkPhysicalDeviceMemoryProperties = 520 bytes).
    // ---------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct VkInstanceCreateInfo
    {
        public int sType;
        public void* pNext;
        public uint flags;
        public void* pApplicationInfo;
        public uint enabledLayerCount;
        public byte** ppEnabledLayerNames;
        public uint enabledExtensionCount;
        public byte** ppEnabledExtensionNames;
        public void* pEnabledFeatures;
    }

    // sizeof = 824 bytes. Only the fields up to deviceName are read; the
    // trailing fixed buffer swallows the rest (UUID, limits, sparse props).
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct VkPhysicalDeviceProperties
    {
        public uint apiVersion;        // 0
        public uint driverVersion;     // 4
        public uint vendorID;          // 8
        public uint deviceID;          // 12
        public int deviceType;         // 16
        public fixed byte deviceName[VK_MAX_PHYSICAL_DEVICE_NAME_SIZE]; // 20 (256)
        public fixed byte rest[548];   // pad to 824
    }

    // sizeof = 520 bytes. memoryHeaps start at offset 264; each heap is 16
    // bytes { ulong size; uint flags; } for up to 16 heaps.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct VkPhysicalDeviceMemoryProperties
    {
        public uint memoryTypeCount;       // 0
        public fixed byte memoryTypes[256]; // 4 (32 x 8)
        public uint memoryHeapCount;       // 260
        public fixed byte memoryHeaps[256]; // 264 (16 x 16)
    }

    private static unsafe class VulkanNative
    {
        private const string Lib = "libvulkan.so.1";

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern int vkCreateInstance(void* pCreateInfo, void* pAllocator, ulong* pInstance);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern int vkEnumeratePhysicalDevices(ulong instance, uint* pPhysicalDeviceCount, ulong* pPhysicalDevices);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern void vkGetPhysicalDeviceProperties(ulong physicalDevice, void* pProperties);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern void vkGetPhysicalDeviceMemoryProperties(ulong physicalDevice, void* pMemoryProperties);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern void vkDestroyInstance(ulong instance, void* pAllocator);
    }

    /// <summary>
    /// Enumerates all Vulkan physical devices on the system.
    /// Returns an empty list when the Vulkan loader or no device is available.
    /// </summary>
    public static unsafe List<VulkanDeviceInfo> EnumerateDevices()
    {
        var result = new List<VulkanDeviceInfo>();
        ulong instance = 0;
        bool instanceCreated = false;

        try
        {
            var createInfo = stackalloc VkInstanceCreateInfo[1];
            createInfo[0].sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO;
            createInfo[0].pNext = null;
            createInfo[0].flags = 0;
            createInfo[0].pApplicationInfo = null;
            createInfo[0].enabledLayerCount = 0;
            createInfo[0].ppEnabledLayerNames = null;
            createInfo[0].enabledExtensionCount = 0;
            createInfo[0].ppEnabledExtensionNames = null;
            createInfo[0].pEnabledFeatures = null;

            int createResult = VulkanNative.vkCreateInstance(&createInfo[0], null, &instance);
            if (createResult != 0)
            {
                System.Console.WriteLine($"[DEBUG_LOG] Vulkan: vkCreateInstance failed (result={createResult})");
                return result;
            }
            instanceCreated = true;

            uint count = 0;
            int probe = VulkanNative.vkEnumeratePhysicalDevices(instance, &count, null);
            if (probe != 0 || count == 0)
            {
                System.Console.WriteLine($"[DEBUG_LOG] Vulkan: no physical devices found (result={probe})");
                return result;
            }

            var deviceHandles = new ulong[count];
            fixed (ulong* handlePtr = deviceHandles)
            {
                int enumResult = VulkanNative.vkEnumeratePhysicalDevices(instance, &count, handlePtr);
                if (enumResult != 0)
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Vulkan: vkEnumeratePhysicalDevices failed (result={enumResult})");
                    return result;
                }

                var properties = stackalloc VkPhysicalDeviceProperties[1];
                var memory = stackalloc VkPhysicalDeviceMemoryProperties[1];

                for (uint i = 0; i < count; i++)
                {
                    VulkanNative.vkGetPhysicalDeviceProperties(deviceHandles[i], &properties[0]);
                    VulkanNative.vkGetPhysicalDeviceMemoryProperties(deviceHandles[i], &memory[0]);

                    // Sum all device-local memory heaps (the memory usable by the GPU).
                    long deviceLocalBytes = 0;
                    uint heapCount = memory[0].memoryHeapCount;
                    if (heapCount > 16)
                    {
                        heapCount = 16;
                    }
                    for (uint h = 0; h < heapCount; h++)
                    {
                        // Each heap is 16 bytes: size (offset 0, uint64) + flags (offset 8, uint32).
                        byte* heap = memory[0].memoryHeaps + (h * 16);
                        ulong size = *(ulong*)heap;
                        uint flags = *(uint*)(heap + 8);
                        if ((flags & VK_MEMORY_HEAP_DEVICE_LOCAL_BIT) != 0)
                        {
                            deviceLocalBytes += (long)size;
                        }
                    }

                    string name = ReadCstring(properties[0].deviceName);
                    if (name.Length == 0)
                    {
                        name = $"GPU {i}";
                    }

                    result.Add(new VulkanDeviceInfo(
                        Index: (int)i,
                        Name: name,
                        Type: MapDeviceType(properties[0].deviceType),
                        Vendor: MapVendor(properties[0].vendorID),
                        MemoryMB: (int)(deviceLocalBytes / 1024 / 1024)));
                }
            }
        }
        catch (Exception ex)
        {
            // No Vulkan loader installed (or driver failure) - report and fall back to CPU.
            System.Console.WriteLine($"[DEBUG_LOG] Vulkan device enumeration failed: {ex.Message}");
        }
        finally
        {
            if (instanceCreated)
            {
                VulkanNative.vkDestroyInstance(instance, null);
            }
        }

        return result;
    }

    private static unsafe string ReadCstring(byte* buffer)
    {
        int len = 0;
        while (len < VK_MAX_PHYSICAL_DEVICE_NAME_SIZE && buffer[len] != 0)
        {
            len++;
        }
        return len > 0 ? System.Text.Encoding.UTF8.GetString(buffer, len).Trim() : string.Empty;
    }

    private static string MapDeviceType(int type) => type switch
    {
        VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU => "Discrete",
        VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU => "Integrated",
        VK_PHYSICAL_DEVICE_TYPE_CPU => "CPU",
        VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU => "Virtual",
        _ => "Other",
    };

    private static string MapVendor(uint vendorId) =>
        VendorNames.TryGetValue(vendorId, out var name) ? name : $"Vendor 0x{vendorId:X4}";
}