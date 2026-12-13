using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// 生成器在 Assembly-CSharp-Editor、绑定组件在 GameLogic，测试程序集不能直接引用，按公开成员反射调用；
    /// 绑定组件的序列化字段经 SerializedObject 读写。
    /// </summary>
    internal static class UIScriptGeneratorApi
    {
        private static readonly Type s_generator = Type.GetType("DGame.UIScriptGenerator, Assembly-CSharp-Editor", true);
        public static readonly Type BindType = Type.GetType("GameLogic.UIBindComponent, GameLogic", true);
        public static readonly Type TextType = Type.GetType("UnityEngine.UI.Text, UnityEngine.UI", true);
        public static readonly Type ImageType = Type.GetType("UnityEngine.UI.Image, UnityEngine.UI", true);
        public static readonly Type ButtonType = Type.GetType("UnityEngine.UI.Button, UnityEngine.UI", true);
        public static readonly Type TmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro", true);

        public static IReadOnlyList<string> GenerateBindings(string prefabPath) => Invoke("GenerateBindings", prefabPath);

        public static IReadOnlyList<string> CheckBindings(string prefabPath) => Invoke("CheckBindings", prefabPath);

        public static IReadOnlyList<string> CheckBindings(GameObject prefabRoot) => Invoke("CheckBindings", prefabRoot);

        public static IReadOnlyList<string> CheckAllBindings() => Invoke("CheckAllBindings");

        /// <summary>绑定组件列表里各组件所在节点的名字（按序号）。</summary>
        public static string[] BoundNames(Component bind)
        {
            var list = new SerializedObject(bind).FindProperty("m_components");
            return Enumerable.Range(0, list.arraySize)
                .Select(i => (list.GetArrayElementAtIndex(i).objectReferenceValue as Component)?.gameObject.name)
                .ToArray();
        }

        public static Component BoundComponent(Component bind, int index) =>
            new SerializedObject(bind).FindProperty("m_components").GetArrayElementAtIndex(index).objectReferenceValue as Component;

        /// <summary>给节点挂绑定组件并填类名、UI 类型与生成目录。</summary>
        public static Component AddBind(GameObject node, string className, string uiType, string genCodePath)
        {
            var bind = node.AddComponent(BindType);
            var so = new SerializedObject(bind);
            so.FindProperty("className").stringValue = className;
            so.FindProperty("uiType").stringValue = uiType;
            so.FindProperty("genCodePath").stringValue = genCodePath;
            so.ApplyModifiedPropertiesWithoutUndo();
            return bind;
        }

        private static IReadOnlyList<string> Invoke(string name, params object[] args)
        {
            var method = s_generator.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null,
                args.Select(arg => arg.GetType()).ToArray(), null);
            try
            {
                return (IReadOnlyList<string>)method.Invoke(null, args);
            }
            catch (TargetInvocationException e)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
