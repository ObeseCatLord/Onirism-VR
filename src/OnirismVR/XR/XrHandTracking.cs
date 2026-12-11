using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OnirismVR.XR
{
    // XR_EXT_hand_tracking (+ XR_EXT_hand_tracking_data_source): 26 hand joints per hand. With Index controllers the
    // runtime derives them from the controllers' finger sensing (the "controller" data source).
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrSystemHandTrackingPropertiesEXT { public XrStructureType type; public void* next; public uint supportsHandTracking; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHandTrackerCreateInfoEXT { public XrStructureType type; public void* next; public int hand; public int handJointSet; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHandTrackingDataSourceInfoEXT { public XrStructureType type; public void* next; public uint requestedDataSourceCount; public int* requestedDataSources; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHandJointsLocateInfoEXT { public XrStructureType type; public void* next; public ulong baseSpace; public long time; }
    [StructLayout(LayoutKind.Sequential)]
    public struct XrHandJointLocationEXT { public ulong locationFlags; public XrPosef pose; public float radius; }
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct XrHandJointLocationsEXT { public XrStructureType type; public void* next; public uint isActive; public uint jointCount; public XrHandJointLocationEXT* jointLocations; }

    /// <summary>Joint positions/rotations of both hands in tracking space (Unity conventions).</summary>
    public unsafe class XrHandTracking
    {
        public const XrStructureType SystemProps = (XrStructureType)1000051000, CreateInfo = (XrStructureType)1000051001,
            LocateInfo = (XrStructureType)1000051002, Locations = (XrStructureType)1000051003, DataSourceInfo = (XrStructureType)1000428000;
        public const int JointCount = 26;
        // joint indices (XrHandJointEXT)
        public const int Palm = 0, Wrist = 1, ThumbMeta = 2, ThumbProx = 3, ThumbDist = 4, ThumbTip = 5,
            IndexMeta = 6, MiddleMeta = 11, RingMeta = 16, LittleMeta = 21;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate XrResult CreateFn(ulong session, XrHandTrackerCreateInfoEXT* info, ulong* tracker);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate XrResult DestroyFn(ulong tracker);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate XrResult LocateFn(ulong tracker, XrHandJointsLocateInfoEXT* info, XrHandJointLocationsEXT* locations);

        readonly DestroyFn _destroy;
        readonly LocateFn _locate;
        readonly ulong[] _trackers = new ulong[2];
        readonly XrHandJointLocationEXT[] _buf = new XrHandJointLocationEXT[JointCount];

        public readonly bool[] Active = new bool[2];
        public readonly Vector3[][] Pos = { new Vector3[JointCount], new Vector3[JointCount] };
        public readonly Quaternion[][] Rot = { new Quaternion[JointCount], new Quaternion[JointCount] };

        public static XrHandTracking TryCreate(ulong instance, ulong session, bool dataSourceExt)
        {
            try { return new XrHandTracking(instance, session, dataSourceExt); }
            catch (Exception e) { VRLog.Warn("Hand tracking unavailable: " + e.Message); return null; }
        }

        XrHandTracking(ulong instance, ulong session, bool dataSourceExt)
        {
            var create = XrNative.GetProc<CreateFn>(instance, "xrCreateHandTrackerEXT");
            _destroy = XrNative.GetProc<DestroyFn>(instance, "xrDestroyHandTrackerEXT");
            _locate = XrNative.GetProc<LocateFn>(instance, "xrLocateHandJointsEXT");
            if (create == null || _locate == null) throw new Exception("XR_EXT_hand_tracking entry points missing");
            int* sources = stackalloc int[2];
            sources[0] = 1; sources[1] = 2;   // unobstructed (optical) and controller-derived joints
            var ds = new XrHandTrackingDataSourceInfoEXT { type = DataSourceInfo, requestedDataSourceCount = 2, requestedDataSources = sources };
            for (int h = 0; h < 2; h++)
            {
                var ci = new XrHandTrackerCreateInfoEXT { type = CreateInfo, hand = h + 1, handJointSet = 0, next = dataSourceExt ? &ds : null };
                ulong t;
                XrNative.Check(create(session, &ci, &t), "xrCreateHandTrackerEXT");
                _trackers[h] = t;
            }
        }

        public void Locate(ulong baseSpace, long time)
        {
            for (int h = 0; h < 2; h++)
            {
                Active[h] = false;
                if (_trackers[h] == 0) continue;
                fixed (XrHandJointLocationEXT* p = _buf)
                {
                    var li = new XrHandJointsLocateInfoEXT { type = LocateInfo, baseSpace = baseSpace, time = time };
                    var loc = new XrHandJointLocationsEXT { type = Locations, jointCount = JointCount, jointLocations = p };
                    if (_locate(_trackers[h], &li, &loc) < 0 || loc.isActive == 0) continue;
                    const ulong valid = XrConst.SpaceLocationOrientationValid | XrConst.SpaceLocationPositionValid;
                    bool ok = true;
                    for (int j = 0; j < JointCount; j++)
                    {
                        if ((p[j].locationFlags & valid) != valid) { ok = false; break; }
                        Pos[h][j] = XrRuntime.ToUnity(p[j].pose.position);
                        Rot[h][j] = XrRuntime.ToUnity(p[j].pose.orientation);
                    }
                    Active[h] = ok;
                }
            }
        }

        public void Destroy()
        {
            for (int h = 0; h < 2; h++)
                if (_trackers[h] != 0) { _destroy?.Invoke(_trackers[h]); _trackers[h] = 0; }
        }
    }
}
