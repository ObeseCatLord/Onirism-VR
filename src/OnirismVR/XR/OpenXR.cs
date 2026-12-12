// Minimal hand-written OpenXR 1.0 bindings (core + XR_KHR_D3D11_enable) for the Khronos loader.
// Layouts follow the C headers for x64 (pointers 8 bytes, enums 4 bytes, natural alignment).
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OnirismVR.XR
{
    public enum XrResult : int
    {
        Success = 0, TimeoutExpired = 1, SessionLossPending = 3, EventUnavailable = 4,
        SpaceBoundsUnavailable = 7, SessionNotFocused = 8, FrameDiscarded = 9,
        ErrorValidationFailure = -1, ErrorRuntimeFailure = -2, ErrorOutOfMemory = -3,
        ErrorApiVersionUnsupported = -4, ErrorInitializationFailed = -6, ErrorFunctionUnsupported = -7,
        ErrorFeatureUnsupported = -8, ErrorExtensionNotPresent = -9, ErrorLimitReached = -10,
        ErrorSizeInsufficient = -11, ErrorHandleInvalid = -12, ErrorInstanceLost = -13,
        ErrorSessionRunning = -14, ErrorSessionNotRunning = -16, ErrorSessionLost = -17,
        ErrorSystemInvalid = -18, ErrorPathInvalid = -19, ErrorPathCountExceeded = -20,
        ErrorPathFormatInvalid = -21, ErrorPathUnsupported = -22, ErrorLayerInvalid = -23,
        ErrorLayerLimitExceeded = -24, ErrorSwapchainRectInvalid = -25, ErrorSwapchainFormatUnsupported = -26,
        ErrorActionTypeMismatch = -27, ErrorSessionNotReady = -28, ErrorSessionNotStopping = -29,
        ErrorTimeInvalid = -30, ErrorReferenceSpaceUnsupported = -31, ErrorFileAccessError = -32,
        ErrorFileContentsInvalid = -33, ErrorFormFactorUnsupported = -34, ErrorFormFactorUnavailable = -35,
        ErrorApiLayerNotPresent = -36, ErrorCallOrderInvalid = -37, ErrorGraphicsDeviceInvalid = -38,
        ErrorPoseInvalid = -39, ErrorIndexOutOfRange = -40, ErrorViewConfigurationTypeUnsupported = -41,
        ErrorEnvironmentBlendModeUnsupported = -42, ErrorNameDuplicated = -44, ErrorNameInvalid = -45,
        ErrorActionsetNotAttached = -46, ErrorActionsetsAlreadyAttached = -47,
        ErrorLocalizedNameDuplicated = -48, ErrorLocalizedNameInvalid = -49,
        ErrorGraphicsRequirementsCallMissing = -50, ErrorRuntimeUnavailable = -51,
    }

    public enum XrStructureType : int
    {
        Unknown = 0, ApiLayerProperties = 1, ExtensionProperties = 2, InstanceCreateInfo = 3,
        SystemEyeGazeInteractionPropertiesEXT = 1000030000,
        SystemGetInfo = 4, SystemProperties = 5, ViewLocateInfo = 6, View = 7, SessionCreateInfo = 8,
        SwapchainCreateInfo = 9, SessionBeginInfo = 10, ViewState = 11, FrameEndInfo = 12,
        HapticVibration = 13, EventDataBuffer = 16, EventDataInstanceLossPending = 17,
        EventDataSessionStateChanged = 18, ActionStateBoolean = 23, ActionStateFloat = 24,
        ActionStateVector2f = 25, ActionStatePose = 27, ActionSetCreateInfo = 28, ActionCreateInfo = 29,
        InstanceProperties = 32, FrameWaitInfo = 33, CompositionLayerProjection = 35,
        CompositionLayerQuad = 36, ReferenceSpaceCreateInfo = 37, ActionSpaceCreateInfo = 38,
        EventDataReferenceSpaceChangePending = 40, ViewConfigurationView = 41, SpaceLocation = 42,
        SpaceVelocity = 43, FrameState = 44, ViewConfigurationProperties = 45, FrameBeginInfo = 46,
        CompositionLayerProjectionView = 48, EventDataEventsLost = 49,
        InteractionProfileSuggestedBinding = 51, EventDataInteractionProfileChanged = 52,
        InteractionProfileState = 53, SwapchainImageAcquireInfo = 55, SwapchainImageWaitInfo = 56,
        SwapchainImageReleaseInfo = 57, ActionStateGetInfo = 58, HapticActionInfo = 59,
        SessionActionSetsAttachInfo = 60, ActionsSyncInfo = 61,
        GraphicsBindingD3D11KHR = 1000027000, SwapchainImageD3D11KHR = 1000027001,
        GraphicsRequirementsD3D11KHR = 1000027002,
    }

    public enum XrSessionState : int
    {
        Unknown = 0, Idle = 1, Ready = 2, Synchronized = 3, Visible = 4, Focused = 5,
        Stopping = 6, LossPending = 7, Exiting = 8,
    }

    public enum XrReferenceSpaceType : int { View = 1, Local = 2, Stage = 3, LocalFloorEXT = 1000426000 }
    public enum XrActionType : int { BooleanInput = 1, FloatInput = 2, Vector2fInput = 3, PoseInput = 4, VibrationOutput = 100 }

    public static class XrConst
    {
        public const int FormFactorHmd = 1;
        public const int ViewConfigStereo = 2;
        public const int BlendOpaque = 1;
        public const ulong SwapchainUsageColorAttachment = 0x00000001;
        public const ulong SwapchainUsageSampled = 0x00000020;
        public const ulong SwapchainUsageTransferDst = 0x00000010;
        public const ulong SpaceLocationOrientationValid = 0x1;
        public const ulong SpaceLocationPositionValid = 0x2;
        public const ulong SpaceLocationOrientationTracked = 0x4;
        public const ulong SpaceLocationPositionTracked = 0x8;
        public const ulong SpaceVelocityLinearValid = 0x1;
        public const ulong SpaceVelocityAngularValid = 0x2;
        public const ulong LayerBlendTextureSourceAlpha = 0x2;
        public const ulong LayerCorrectChromaticAberration = 0x1;
        public const long InfiniteDuration = 0x7fffffffffffffffL;
        public const long MinHapticDuration = -1;
        public const float FrequencyUnspecified = 0f;
        public static ulong MakeVersion(ulong major, ulong minor, ulong patch) => (major << 48) | (minor << 32) | patch;
    }

    // ---- basic value types ----
    [StructLayout(LayoutKind.Sequential)] public struct XrVector2f { public float x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct XrVector3f { public float x, y, z; }
    [StructLayout(LayoutKind.Sequential)] public struct XrQuaternionf { public float x, y, z, w; }
    [StructLayout(LayoutKind.Sequential)] public struct XrPosef { public XrQuaternionf orientation; public XrVector3f position;
        public static XrPosef Identity => new XrPosef { orientation = new XrQuaternionf { w = 1 } }; }
    [StructLayout(LayoutKind.Sequential)] public struct XrFovf { public float angleLeft, angleRight, angleUp, angleDown; }
    [StructLayout(LayoutKind.Sequential)] public struct XrOffset2Di { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct XrExtent2Di { public int width, height; }
    [StructLayout(LayoutKind.Sequential)] public struct XrExtent2Df { public float width, height; }
    [StructLayout(LayoutKind.Sequential)] public struct XrRect2Di { public XrOffset2Di offset; public XrExtent2Di extent; }
    [StructLayout(LayoutKind.Sequential)] public struct LUID { public uint LowPart; public int HighPart; }

    // ---- structs ----
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrApplicationInfo
    {
        public fixed byte applicationName[128];
        public uint applicationVersion;
        public fixed byte engineName[128];
        public uint engineVersion;
        public ulong apiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrInstanceCreateInfo
    {
        public XrStructureType type; public void* next;
        public ulong createFlags;
        public XrApplicationInfo applicationInfo;
        public uint enabledApiLayerCount; public byte** enabledApiLayerNames;
        public uint enabledExtensionCount; public byte** enabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrExtensionProperties
    {
        public XrStructureType type; public void* next;
        public fixed byte extensionName[128];
        public uint extensionVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrInstanceProperties
    {
        public XrStructureType type; public void* next;
        public ulong runtimeVersion;
        public fixed byte runtimeName[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSystemGetInfo { public XrStructureType type; public void* next; public int formFactor; }

    /// <summary>XR_EXT_eye_gaze_interaction: chained to XrSystemProperties (type 1000030000).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSystemEyeGazeInteractionPropertiesEXT { public XrStructureType type; public void* next; public uint supportsEyeGazeInteraction; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSystemProperties
    {
        public XrStructureType type; public void* next;
        public ulong systemId; public uint vendorId;
        public fixed byte systemName[256];
        public uint maxSwapchainImageHeight, maxSwapchainImageWidth, maxLayerCount;
        public uint orientationTracking, positionTracking;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrGraphicsRequirementsD3D11KHR { public XrStructureType type; public void* next; public LUID adapterLuid; public int minFeatureLevel; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrGraphicsBindingD3D11KHR { public XrStructureType type; public void* next; public IntPtr device; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSessionCreateInfo { public XrStructureType type; public void* next; public ulong createFlags; public ulong systemId; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSessionBeginInfo { public XrStructureType type; public void* next; public int primaryViewConfigurationType; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrReferenceSpaceCreateInfo { public XrStructureType type; public void* next; public XrReferenceSpaceType referenceSpaceType; public XrPosef poseInReferenceSpace; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrViewConfigurationView
    {
        public XrStructureType type; public void* next;
        public uint recommendedImageRectWidth, maxImageRectWidth, recommendedImageRectHeight, maxImageRectHeight;
        public uint recommendedSwapchainSampleCount, maxSwapchainSampleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSwapchainCreateInfo
    {
        public XrStructureType type; public void* next;
        public ulong createFlags, usageFlags; public long format;
        public uint sampleCount, width, height, faceCount, arraySize, mipCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSwapchainImageD3D11KHR { public XrStructureType type; public void* next; public IntPtr texture; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSwapchainImageAcquireInfo { public XrStructureType type; public void* next; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSwapchainImageWaitInfo { public XrStructureType type; public void* next; public long timeout; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSwapchainImageReleaseInfo { public XrStructureType type; public void* next; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrFrameWaitInfo { public XrStructureType type; public void* next; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrFrameState { public XrStructureType type; public void* next; public long predictedDisplayTime, predictedDisplayPeriod; public uint shouldRender; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrFrameBeginInfo { public XrStructureType type; public void* next; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrFrameEndInfo
    {
        public XrStructureType type; public void* next;
        public long displayTime; public int environmentBlendMode;
        public uint layerCount; public void** layers;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrSwapchainSubImage { public ulong swapchain; public XrRect2Di imageRect; public uint imageArrayIndex; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrCompositionLayerProjectionView
    {
        public XrStructureType type; public void* next;
        public XrPosef pose; public XrFovf fov; public XrSwapchainSubImage subImage;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrCompositionLayerProjection
    {
        public XrStructureType type; public void* next;
        public ulong layerFlags; public ulong space;
        public uint viewCount; public XrCompositionLayerProjectionView* views;
    }

    /// <summary>XR_FB_composition_layer_image_layout: chained to a layer, VERTICAL_FLIP (1) = the image is stored bottom-up.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrCompositionLayerImageLayoutFB
    {
        public XrStructureType type; public void* next; public ulong flags;
        public const int Type = 1000040000; public const ulong VerticalFlip = 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrCompositionLayerQuad
    {
        public XrStructureType type; public void* next;
        public ulong layerFlags; public ulong space; public int eyeVisibility;
        public XrSwapchainSubImage subImage; public XrPosef pose; public XrExtent2Df size;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrViewLocateInfo { public XrStructureType type; public void* next; public int viewConfigurationType; public long displayTime; public ulong space; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrViewState { public XrStructureType type; public void* next; public ulong viewStateFlags; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrView { public XrStructureType type; public void* next; public XrPosef pose; public XrFovf fov; }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrEventDataBuffer { public XrStructureType type; public void* next; public fixed byte varying[4000]; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrEventDataSessionStateChanged { public XrStructureType type; public void* next; public ulong session; public XrSessionState state; public long time; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrEventDataReferenceSpaceChangePending
    {
        public XrStructureType type; public void* next; public ulong session; public XrReferenceSpaceType referenceSpaceType;
        public long changeTime; public uint poseValid; public XrPosef poseInPreviousSpace;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionSetCreateInfo
    {
        public XrStructureType type; public void* next;
        public fixed byte actionSetName[64];
        public fixed byte localizedActionSetName[128];
        public uint priority;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionCreateInfo
    {
        public XrStructureType type; public void* next;
        public fixed byte actionName[64];
        public XrActionType actionType;
        public uint countSubactionPaths; public ulong* subactionPaths;
        public fixed byte localizedActionName[128];
    }

    [StructLayout(LayoutKind.Sequential)] public struct XrActionSuggestedBinding { public ulong action, binding; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrInteractionProfileSuggestedBinding
    {
        public XrStructureType type; public void* next;
        public ulong interactionProfile; public uint countSuggestedBindings; public XrActionSuggestedBinding* suggestedBindings;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSessionActionSetsAttachInfo { public XrStructureType type; public void* next; public uint countActionSets; public ulong* actionSets; }
    [StructLayout(LayoutKind.Sequential)] public struct XrActiveActionSet { public ulong actionSet, subactionPath; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionsSyncInfo { public XrStructureType type; public void* next; public uint countActiveActionSets; public XrActiveActionSet* activeActionSets; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionStateGetInfo { public XrStructureType type; public void* next; public ulong action, subactionPath; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionStateBoolean { public XrStructureType type; public void* next; public uint currentState, changedSinceLastSync; public long lastChangeTime; public uint isActive; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionStateFloat { public XrStructureType type; public void* next; public float currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionStateVector2f { public XrStructureType type; public void* next; public XrVector2f currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionStatePose { public XrStructureType type; public void* next; public uint isActive; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrActionSpaceCreateInfo { public XrStructureType type; public void* next; public ulong action, subactionPath; public XrPosef poseInActionSpace; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSpaceLocation { public XrStructureType type; public void* next; public ulong locationFlags; public XrPosef pose; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSpaceVelocity { public XrStructureType type; public void* next; public ulong velocityFlags; public XrVector3f linearVelocity, angularVelocity; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHapticActionInfo { public XrStructureType type; public void* next; public ulong action, subactionPath; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHapticVibration { public XrStructureType type; public void* next; public long duration; public float frequency, amplitude; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrInteractionProfileState { public XrStructureType type; public void* next; public ulong interactionProfile; }

    public static unsafe class XrNative
    {
        const string Lib = "openxr_loader";

        [DllImport(Lib)] public static extern XrResult xrEnumerateInstanceExtensionProperties(byte* layerName, uint capacity, uint* count, XrExtensionProperties* props);
        [DllImport(Lib)] public static extern XrResult xrCreateInstance(XrInstanceCreateInfo* info, ulong* instance);
        [DllImport(Lib)] public static extern XrResult xrDestroyInstance(ulong instance);
        [DllImport(Lib)] public static extern XrResult xrGetInstanceProperties(ulong instance, XrInstanceProperties* props);
        [DllImport(Lib)] public static extern XrResult xrGetInstanceProcAddr(ulong instance, byte* name, IntPtr* function);
        [DllImport(Lib)] public static extern XrResult xrPollEvent(ulong instance, XrEventDataBuffer* buffer);
        [DllImport(Lib)] public static extern XrResult xrGetSystem(ulong instance, XrSystemGetInfo* info, ulong* systemId);
        [DllImport(Lib)] public static extern XrResult xrGetSystemProperties(ulong instance, ulong systemId, XrSystemProperties* props);
        [DllImport(Lib)] public static extern XrResult xrEnumerateViewConfigurationViews(ulong instance, ulong systemId, int viewConfigType, uint capacity, uint* count, XrViewConfigurationView* views);
        [DllImport(Lib)] public static extern XrResult xrCreateSession(ulong instance, XrSessionCreateInfo* info, ulong* session);
        [DllImport(Lib)] public static extern XrResult xrDestroySession(ulong session);
        [DllImport(Lib)] public static extern XrResult xrBeginSession(ulong session, XrSessionBeginInfo* info);
        [DllImport(Lib)] public static extern XrResult xrEndSession(ulong session);
        [DllImport(Lib)] public static extern XrResult xrRequestExitSession(ulong session);
        [DllImport(Lib)] public static extern XrResult xrEnumerateReferenceSpaces(ulong session, uint capacity, uint* count, XrReferenceSpaceType* spaces);
        [DllImport(Lib)] public static extern XrResult xrCreateReferenceSpace(ulong session, XrReferenceSpaceCreateInfo* info, ulong* space);
        [DllImport(Lib)] public static extern XrResult xrCreateActionSpace(ulong session, XrActionSpaceCreateInfo* info, ulong* space);
        [DllImport(Lib)] public static extern XrResult xrLocateSpace(ulong space, ulong baseSpace, long time, XrSpaceLocation* location);
        [DllImport(Lib)] public static extern XrResult xrDestroySpace(ulong space);
        [DllImport(Lib)] public static extern XrResult xrEnumerateSwapchainFormats(ulong session, uint capacity, uint* count, long* formats);
        [DllImport(Lib)] public static extern XrResult xrCreateSwapchain(ulong session, XrSwapchainCreateInfo* info, ulong* swapchain);
        [DllImport(Lib)] public static extern XrResult xrDestroySwapchain(ulong swapchain);
        [DllImport(Lib)] public static extern XrResult xrEnumerateSwapchainImages(ulong swapchain, uint capacity, uint* count, void* images);
        [DllImport(Lib)] public static extern XrResult xrAcquireSwapchainImage(ulong swapchain, XrSwapchainImageAcquireInfo* info, uint* index);
        [DllImport(Lib)] public static extern XrResult xrWaitSwapchainImage(ulong swapchain, XrSwapchainImageWaitInfo* info);
        [DllImport(Lib)] public static extern XrResult xrReleaseSwapchainImage(ulong swapchain, XrSwapchainImageReleaseInfo* info);
        [DllImport(Lib)] public static extern XrResult xrWaitFrame(ulong session, XrFrameWaitInfo* info, XrFrameState* state);
        [DllImport(Lib)] public static extern XrResult xrBeginFrame(ulong session, XrFrameBeginInfo* info);
        [DllImport(Lib)] public static extern XrResult xrEndFrame(ulong session, XrFrameEndInfo* info);
        [DllImport(Lib)] public static extern XrResult xrLocateViews(ulong session, XrViewLocateInfo* info, XrViewState* state, uint capacity, uint* count, XrView* views);
        [DllImport(Lib)] public static extern XrResult xrStringToPath(ulong instance, byte* pathString, ulong* path);
        [DllImport(Lib)] public static extern XrResult xrCreateActionSet(ulong instance, XrActionSetCreateInfo* info, ulong* actionSet);
        [DllImport(Lib)] public static extern XrResult xrCreateAction(ulong actionSet, XrActionCreateInfo* info, ulong* action);
        [DllImport(Lib)] public static extern XrResult xrSuggestInteractionProfileBindings(ulong instance, XrInteractionProfileSuggestedBinding* info);
        [DllImport(Lib)] public static extern XrResult xrAttachSessionActionSets(ulong session, XrSessionActionSetsAttachInfo* info);
        [DllImport(Lib)] public static extern XrResult xrSyncActions(ulong session, XrActionsSyncInfo* info);
        [DllImport(Lib)] public static extern XrResult xrGetActionStateBoolean(ulong session, XrActionStateGetInfo* info, XrActionStateBoolean* state);
        [DllImport(Lib)] public static extern XrResult xrGetActionStateFloat(ulong session, XrActionStateGetInfo* info, XrActionStateFloat* state);
        [DllImport(Lib)] public static extern XrResult xrGetActionStateVector2f(ulong session, XrActionStateGetInfo* info, XrActionStateVector2f* state);
        [DllImport(Lib)] public static extern XrResult xrGetActionStatePose(ulong session, XrActionStateGetInfo* info, XrActionStatePose* state);
        [DllImport(Lib)] public static extern XrResult xrApplyHapticFeedback(ulong session, XrHapticActionInfo* info, XrHapticVibration* vibration);
        [DllImport(Lib)] public static extern XrResult xrGetCurrentInteractionProfile(ulong session, ulong topLevelUserPath, XrInteractionProfileState* state);
        [DllImport(Lib)] public static extern XrResult xrPathToString(ulong instance, ulong path, uint capacity, uint* count, byte* buffer);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate XrResult PFN_xrGetD3D11GraphicsRequirementsKHR(ulong instance, ulong systemId, XrGraphicsRequirementsD3D11KHR* req);

        public static void WriteString(byte* dst, int capacity, string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            int n = Math.Min(bytes.Length, capacity - 1);
            for (int i = 0; i < n; i++) dst[i] = bytes[i];
            dst[n] = 0;
        }

        public static string ReadString(byte* src, int capacity)
        {
            int n = 0; while (n < capacity && src[n] != 0) n++;
            return Encoding.UTF8.GetString(src, n);
        }

        public static T GetProc<T>(ulong instance, string name) where T : class
        {
            var bytes = Encoding.ASCII.GetBytes(name + "\0");
            IntPtr fn = IntPtr.Zero;
            fixed (byte* p = bytes)
            {
                var r = xrGetInstanceProcAddr(instance, p, &fn);
                if (r != XrResult.Success || fn == IntPtr.Zero) return null;
            }
            return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
        }

        public static ulong StringToPath(ulong instance, string path)
        {
            var bytes = Encoding.ASCII.GetBytes(path + "\0");
            ulong result = 0;
            fixed (byte* p = bytes) Check(xrStringToPath(instance, p, &result), "xrStringToPath " + path);
            return result;
        }

        public static void Check(XrResult r, string what)
        {
            if (r < 0) throw new OpenXRException(what, r);
        }
    }

    public class OpenXRException : Exception
    {
        public XrResult Result;
        public OpenXRException(string what, XrResult r) : base($"{what} failed: {r} ({(int)r})") { Result = r; }
    }
}
