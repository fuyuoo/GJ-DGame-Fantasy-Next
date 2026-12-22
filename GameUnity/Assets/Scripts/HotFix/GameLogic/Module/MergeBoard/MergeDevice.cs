using System;
using UnityEngine;

namespace GameLogic
{
    /// <summary>联机会话读取的设备信息，联机 PlayMode 换成受控值。</summary>
    internal static class MergeDevice
    {
        public static Func<MergeNetworkKind> NetworkKind = () => Application.internetReachability switch
        {
            NetworkReachability.NotReachable => MergeNetworkKind.None,
            NetworkReachability.ReachableViaCarrierDataNetwork => MergeNetworkKind.Mobile,
            _ => MergeNetworkKind.Wifi
        };

        /// <summary>系统时间，用来算后台时长：手机深度休眠时单调时钟会停。</summary>
        public static Func<DateTime> UtcNow = () => DateTime.UtcNow;

        /// <summary>没同步完的操作存在哪个目录下。</summary>
        public static Func<string> SaveRoot = () => Application.persistentDataPath;
    }
}
