using System;
using System.Collections.Generic;
using DGame;
using DG.Tweening;
using UnityEngine;

namespace Launcher
{
    public static class LauncherMgr
    {
        /// <summary>登录页的弹出动画约 0.3 秒，没铺满前四周会露出底下。</summary>
        private const float LOGIN_COVER_SECONDS = 0.5f;
        private static string UI_ROOT_PATH = "UIRoot/UICanvas";
        private static string UI_WINDOW_PATH = "UIWindow/";
        private static Transform m_uiRoot;
        private static readonly Dictionary<string, UIBase> m_uiMapDict = new Dictionary<string, UIBase>(4);

        public static void Initialize()
        {
            m_uiRoot = GameObject.Find(UI_ROOT_PATH)?.transform;

            if (m_uiRoot == null)
            {
                DLogger.Error($"======== 找不到 UIRoot 节点 请检查资源路径或Hierarchy窗口中的游戏对象 ========");
                return;
            }

            // DLogger.Info("======== 初始化 LauncherMgr 完成 ========");
        }

        public static void ShowUI<T>(object param = null) where T : UIBase, new()
        {
            string uiName = typeof(T).Name;
            if (string.IsNullOrEmpty(uiName))
            {
                DLogger.Warning($"======== LauncherMgr.ShowUI UIName 为空 ========");
                return;
            }

            if (!m_uiMapDict.TryGetValue(uiName, out var uiBase))
            {
                UnityEngine.Object obj = Resources.Load(UI_WINDOW_PATH + uiName);
                if (obj != null)
                {
                    var uiWindow = UnityEngine.Object.Instantiate(obj) as GameObject;

                    if (uiWindow != null)
                    {
                        uiWindow.transform.SetParent(m_uiRoot.transform);
                        uiWindow.name = uiName;
                        uiWindow.transform.localScale = Vector3.one;
                        uiWindow.transform.localPosition = Vector3.zero;
                        uiWindow.transform.localRotation = Quaternion.identity;
                        RectTransform rectTransform = uiWindow.GetComponent<RectTransform>();
                        rectTransform.sizeDelta = Vector2.zero;

                        uiBase = new T();
                        uiBase.gameObject = uiWindow;
                        uiBase.CallScriptGenerator();
                        m_uiMapDict[uiName] = uiBase;
                    }
                }
            }
            uiBase?.Show();
            uiBase?.OnInit(param);
        }

        public static void CloseUI(UIBase uiWindow)
        {
            CloseUI(uiWindow.GetType().Name);
        }

        public static void CloseUI<T>() where T : UIBase
        {
            CloseUI(typeof(T).Name);
        }

        public static void CloseUI(string uiName)
        {
            if (string.IsNullOrEmpty(uiName))
            {
                DLogger.Warning($"======== LauncherMgr.HideUI UIName 为空 ========");
                return;
            }

            if (!m_uiMapDict.TryGetValue(uiName, out var uiWindow))
            {
                return;
            }

            uiWindow?.Hide();
            UnityEngine.Object.DestroyImmediate(uiWindow?.gameObject);
            m_uiMapDict.Remove(uiName);
            if (uiWindow is LoadTipsUI)
            {
                GetActiveUI<LoadUpdateUI>()?.SetProgressVisible(true);
            }
        }

        public static T GetActiveUI<T>() where T : UIBase
        {
            return GetActiveUI(typeof(T).Name) as T;
        }

        public static UIBase GetActiveUI(string uiName)
        {
            return m_uiMapDict.GetValueOrDefault(uiName);
        }

        public static void HideAllUI()
        {
            foreach (var ui in m_uiMapDict.Values)
            {
                ui?.Hide();
                UnityEngine.Object.Destroy(ui?.gameObject);
            }
            m_uiMapDict.Clear();
        }

        /// <summary>登录页已打开、盖在启动画面上面：等它铺满再关启动画面。</summary>
        internal static void HideUnderLogin() => DOVirtual.DelayedCall(LOGIN_COVER_SECONDS, HideAllUI);

        #region UI调用

        /// <summary>弹对话框。背后是启动画面，进度条在对话框关掉后才恢复。</summary>
        /// <param name="cancelText">第二个按钮的文字，不传就只有一个按钮。</param>
        public static void ShowMessageBox(string desc, string confirmText, Action onConfirm, string cancelText = null, Action onCancel = null)
        {
            if (GetActiveUI<LoadUpdateUI>() == null)
            {
                ShowUI<LoadUpdateUI>();
            }
            GetActiveUI<LoadUpdateUI>()?.SetProgressVisible(false);
            ShowUI<LoadTipsUI>(desc);
            GetActiveUI<LoadTipsUI>()?.SetButtons(confirmText, onConfirm, cancelText, onCancel);
        }

        /// <summary>只换更新界面的文字，不重置进度和按钮；下载中逐帧刷新用。</summary>
        public static void RefreshUpdateText(string text) => GetActiveUI<LoadUpdateUI>()?.RefreshText(text);

        /// <summary>在更新界面显示“先进游戏”按钮，<paramref name="onClick"/> 为空时隐藏；重新 ShowUI 也会隐藏它。</summary>
        public static void SetPlayNow(Action onClick) => GetActiveUI<LoadUpdateUI>()?.SetPlayNow(onClick);

        public static void RefreshProgress(float progress)
        {
            var ui = GetActiveUI<LoadUpdateUI>();

            if (ui == null)
            {
                ShowUI<LoadUpdateUI>();
                ui = GetActiveUI<LoadUpdateUI>();
            }
            ui?.RefreshProgress(progress);
        }

        #endregion
    }
}