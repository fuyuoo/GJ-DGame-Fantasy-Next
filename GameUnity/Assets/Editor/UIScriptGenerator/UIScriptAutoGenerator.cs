using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameLogic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace DGame
{
    public partial class UIScriptGenerator
    {
        private static void CheckVariableNames()
        {
            var cnt = (int)UIFieldCodeStyle.Max;
            VARIABLE_NAME_REGEX = new string[cnt];

            for (int i = 0; i < cnt; i++)
            {
                VARIABLE_NAME_REGEX[i] = GetPrefixNameByCodeStyle((UIFieldCodeStyle)i);
            }
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent", priority = 84)]
        public static void UIPropertyBindComponent()
        {
            GenerateCSharpScript(false);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent", true)]
        public static bool ValidateUIPropertyBindComponent()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent - UniTask", priority = 85)]
        public static void UIPropertyBindComponentUniTask()
        {
            GenerateCSharpScript(false, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent - UniTask", true)]
        public static bool ValidateUIPropertyBindComponentUniTask()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponent", priority = 86)]
        public static void UIPropertyAndListenerBindComponent()
        {
            GenerateCSharpScript(true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponent", true)]
        public static bool ValidateUIPropertyAndListenerBindComponent()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponentUniTask - UniTask", priority = 87)]
        public static void UIPropertyAndListenerBindComponentUniTask()
        {
            GenerateCSharpScript(true, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponentUniTask - UniTask", true)]
        public static bool ValidateUIPropertyAndListenerBindComponentUniTask()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        #region GenerateGenCSharp

        private static string GetUITypeName(string uiGenTypeName, string fileName, string itemName = null, string dataTypeName = null)
        {
            var uiGenType = UIScriptGeneratorSettings.GetUIGenType(uiGenTypeName);

            if (uiGenType == null)
            {
                return "UIWindow";
            }

            if (uiGenType.bothGeneric)
            {
                return $"{uiGenType.uiTypeName}<{itemName}, {dataTypeName}>";
            }
            return !uiGenType.isGeneric ? uiGenType.uiTypeName : $"{uiGenType.uiTypeName}<{fileName}>";
        }

        /// <summary>选中节点的绑定代码进剪贴板（人工粘贴用；写文件走 <see cref="GenerateBindings(string)"/>），内容见 <see cref="ClipboardScript"/>。</summary>
        public static bool GenerateCSharpScript(bool includeListener, bool isUniTask = false)
        {
            var root = Selection.activeTransform;
            if (root == null)
            {
                return false;
            }

            string code = ClipboardScript(root, includeListener, isUniTask);
            m_textEditor.Delete();
            m_textEditor.text = code;
            m_textEditor.SelectAll();
            m_textEditor.Copy();
            Debug.Log($"<color=#1E90FF>脚本已生成到剪贴板，请自行Ctl+V粘贴</color>");
            return true;
        }

        /// <summary>
        /// 剪贴板代码的内容：includeListener 为 false 时只省回调声明，监听注册照旧。
        /// 场景里的 Prefab 实例按源 Prefab 的对应节点生成，与写文件读同一份。节点问题记进 Console，不中断。
        /// </summary>
        public static string ClipboardScript(Transform root, bool includeListener, bool isUniTask)
        {
            root = BindingSource(root);
            var widgetPrefix = GetUIWidgetName();
            bool isWidget = root.name.StartsWith(widgetPrefix);
            string className = isWidget ? root.name.Replace(widgetPrefix, string.Empty) : root.name;
            var errors = new List<string>();
            string code = BuildScript(root, root.name, includeListener, isUniTask, className,
                isWidget ? "UIWidget" : "UIWindow", new List<Component>(), errors);
            foreach (var error in errors)
            {
                Debug.LogError(error, root);
            }
            return code;
        }

        /// <summary>
        /// 遍历 root 的子节点，同一次遍历得到组件列表（写进 components）和 _Gen 代码，序号即列表下标。
        /// 节点缺前缀要求的组件、字段重名时写进 errors，该节点不进列表和代码。返回的代码用 LF 换行。
        /// </summary>
        private static string BuildScript(Transform root, string label, bool includeListener, bool isUniTask,
            string className, string uiTypeName, List<Component> components, List<string> errors)
        {
            CheckVariableNames();
            var script = new BindingScript(root, label, isUniTask, components, errors);
            script.Var.AppendLine($"\t\tprivate UIBindComponent m_bindComponent;");
            script.Bind.AppendLine($"\t\t\tm_bindComponent = gameObject.GetComponent<UIBindComponent>();");
            CollectBindings(root, script);
            StringBuilder strFile = new StringBuilder();

            if (includeListener)
            {
                strFile.AppendLine("//----------------------------------------------------------");
                strFile.AppendLine("// <auto-generated>");
                strFile.AppendLine("// -This code was generated.");
                strFile.AppendLine("// -Changes to this file may cause incorrect behavior.");
                strFile.AppendLine("// -will be lost if the code is regenerated.");
                strFile.AppendLine("// <auto-generated/>");
                strFile.AppendLine("//----------------------------------------------------------");
                if (script.UsesTmp)
                {
                    strFile.AppendLine("using TMPro;");
                }
                if (isUniTask)
                {
                    strFile.AppendLine("using Cysharp.Threading.Tasks;");
                }

                strFile.AppendLine("using UnityEngine;");
                strFile.AppendLine("using UnityEngine.UI;");
                strFile.AppendLine();
                strFile.AppendLine($"namespace {UIScriptGeneratorSettings.GetUINameSpace()}");
                strFile.AppendLine("{");
                strFile.AppendLine($"\tpublic partial class {className} : {uiTypeName}");
                strFile.AppendLine("\t{");
            }

            // 脚本工具生成的代码
            strFile.AppendLine($"\t\t#region 脚本工具生成的代码");
            strFile.AppendLine();
            strFile.AppendLine(script.Var.ToString());
            strFile.AppendLine("\t\tprotected override void ScriptGenerator()");
            strFile.AppendLine("\t\t{");
            strFile.Append(script.Bind.ToString());
            strFile.Append(script.OnCreate.ToString());
            strFile.AppendLine("\t\t}");
            strFile.AppendLine();
            strFile.Append($"\t\t#endregion");
            strFile.AppendLine();

            if (includeListener)
            {
                strFile.AppendLine();
                strFile.AppendLine("\t\t#region 事件");
                strFile.AppendLine();
                strFile.Append(script.Callback.ToString());
                strFile.AppendLine($"\t\t#endregion");
                strFile.AppendLine("\t}");
                strFile.AppendLine("}");
            }

            return strFile.ToString().Replace("\r\n", "\n");
        }

        private sealed class BindingScript
        {
            public readonly Transform Root;
            public readonly string Label;
            public readonly bool IsUniTask;
            public readonly List<Component> Components;
            public readonly List<string> Errors;
            public readonly HashSet<string> Fields = new HashSet<string>();
            public readonly StringBuilder Var = new StringBuilder();
            public readonly StringBuilder Bind = new StringBuilder();
            public readonly StringBuilder OnCreate = new StringBuilder();
            public readonly StringBuilder Callback = new StringBuilder();
            /// <summary>有 TMP 字段时生成文件才写 using TMPro。</summary>
            public bool UsesTmp;

            public BindingScript(Transform root, string label, bool isUniTask, List<Component> components, List<string> errors)
            {
                Root = root;
                Label = label;
                IsUniTask = isUniTask;
                Components = components;
                Errors = errors;
            }
        }

        private static void CollectBindings(Transform transform, BindingScript script)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteBinding(child, script);
                // 跳过 "m_item" 子树：模板有自己的绑定组件
                if (child.name.StartsWith(GetUIWidgetName()))
                {
                    continue;
                }

                CollectBindings(child, script);
            }
        }

        private static void WriteBinding(Transform child, BindingScript script)
        {
            // 查找相关的规则定义
            var rule = UIScriptGeneratorSettings.GetScriptGenerateRulers()
                .Find(r => child.name.StartsWith(r.uiElementRegex));
            if (rule == null)
            {
                return;
            }

            string varName = GetVariableName(child.name);
            if (string.IsNullOrEmpty(varName))
            {
                return;
            }

            var componentName = rule.componentName.ToString();
            string where = $"{script.Label} 节点 {GetNodePath(child)}";
            var component = FindBoundComponent(child, rule);
            if (component == null)
            {
                script.Errors.Add($"{where}：名字前缀 {rule.uiElementRegex} 要求组件 {componentName}，节点上没有");
                return;
            }
            if (!script.Fields.Add(varName))
            {
                script.Errors.Add($"{where}：字段 {varName} 在 {GetNodePath(script.Root)} 的绑定里重名");
                return;
            }

            int index = script.Components.Count;
            script.Components.Add(component);
            script.Var.AppendLine($"\t\tprivate {componentName} {varName};");
            script.UsesTmp |= rule.componentName is UIComponentName.TextMeshProUGUI
                or UIComponentName.TMP_InputField or UIComponentName.TMP_Dropdown;

            if (rule.componentName == UIComponentName.GameObject)
            {
                script.Bind.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<RectTransform>({index}).gameObject;");
            }
            else if (rule.isUIWidget)
            {
                script.Bind.AppendLine($"\t\t\t{varName} = CreateWidget<{componentName}>(m_bindComponent.GetComponent<RectTransform>({index}).gameObject);");
            }
            else
            {
                script.Bind.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<{componentName}>({index});");
            }

            if (!HasListener(component))
            {
                return;
            }

            switch (rule.componentName)
            {
                case UIComponentName.Button:
                    var btnFuncName = GetButtonFuncName(varName);

                    if (script.IsUniTask)
                    {
                        script.OnCreate.AppendLine(
                            $"\t\t\t{varName}.onClick.AddListener(UniTask.UnityAction({btnFuncName}));");
                        script.Callback.AppendLine($"\t\tprivate partial UniTaskVoid {btnFuncName}();");
                    }
                    else
                    {
                        script.OnCreate.AppendLine($"\t\t\t{varName}.onClick.AddListener({btnFuncName});");
                        script.Callback.AppendLine($"\t\tprivate partial void {btnFuncName}();");
                    }

                    script.Callback.AppendLine();
                    break;

                case UIComponentName.Toggle:
                    var toggleFuncName = GetToggleFuncName(varName);
                    script.OnCreate.AppendLine($"\t\t\t{varName}.onValueChanged.AddListener({toggleFuncName});");
                    script.Callback.AppendLine($"\t\tprivate partial void {toggleFuncName}(bool isOn);");
                    script.Callback.AppendLine();
                    break;

                case UIComponentName.Slider:
                    var sliderFuncName = GetSliderFuncName(varName);
                    script.OnCreate.AppendLine($"\t\t\t{varName}.onValueChanged.AddListener({sliderFuncName});");
                    script.Callback.AppendLine($"\t\tprivate partial void {sliderFuncName}(float value);");
                    script.Callback.AppendLine();
                    break;
            }
        }

        /// <summary>
        /// 是否生成监听与回调（声明、监听注册、首次实现桩共用）：按钮、开关总是生成；滑条看读取到的 Prefab 里序列化的
        /// interactable，关闭表示只由代码设值，只生成字段。运行时禁用、父级 CanvasGroup 与节点激活都不参与判定。
        /// </summary>
        private static bool HasListener(Component component) => component is not Slider slider || slider.interactable;

        /// <summary>前缀规则对应的组件：GameObject 与 Widget 绑 RectTransform，其余按组件类型取。</summary>
        private static Component FindBoundComponent(Transform child, UIScriptGenerateRuler rule)
        {
            if (rule.componentName == UIComponentName.GameObject || rule.isUIWidget)
            {
                return child.GetComponent<RectTransform>();
            }

            var componentType = GetComponentTypeFromEnumName(rule.componentName) ??
                GetComponentTypeFromEnumName(rule.componentName.ToString());
            return componentType != null && typeof(Component).IsAssignableFrom(componentType)
                ? child.GetComponent(componentType)
                : null;
        }

        /// <summary>从最外层节点起的层级路径，用于报错。</summary>
        private static string GetNodePath(Transform node)
        {
            var path = new StringBuilder(node.name);
            for (var current = node.parent; current != null; current = current.parent)
            {
                path.Insert(0, GAP).Insert(0, current.name);
            }
            return path.ToString();
        }

        #endregion

        #region GenerateImpCSharp

        /// <summary>
        /// 实现类不存在时写出空的事件实现，与生成文件里的回调声明同一判定（<see cref="HasListener"/>）；已存在时不写，返回 false。
        /// 与 <see cref="GenerateBindings(UIBindComponent)"/> 读同一份绑定源：场景实例取源 Prefab 里的对应节点，类名与路径也从那里取。
        /// </summary>
        public static bool GenerateImpCSharpScript(UIBindComponent bind)
        {
            var source = BindingSource(bind.transform).GetComponent<UIBindComponent>();
            var so = new SerializedObject(source);
            return GenerateImpCSharpScript(source.transform, so.FindProperty("className").stringValue,
                so.FindProperty("impCodePath").stringValue);
        }

        private static bool GenerateImpCSharpScript(Transform root, string className, string impSavePath)
        {
            string path = impSavePath?.Replace("\\", "/");
            if (root == null || string.IsNullOrEmpty(className) || string.IsNullOrEmpty(path))
            {
                return false;
            }
            var filePath = Path.Combine(path, $"{className}.cs").Replace("\\", "/");
            if (File.Exists(filePath))
            {
                return false;
            }

            CheckVariableNames();
            StringBuilder strCallback = new StringBuilder();
            AutoImpErgodic(root, ref strCallback);
            StringBuilder strFile = new StringBuilder();

#if TextMeshPro
            strFile.AppendLine("using TMPro;");
#endif
            strFile.AppendLine("using UnityEngine;");
            strFile.AppendLine("using UnityEngine.UI;");
            strFile.AppendLine("using DGame;");
            strFile.AppendLine();
            strFile.AppendLine($"namespace {UIScriptGeneratorSettings.GetUINameSpace()}");
            strFile.AppendLine("{");
            strFile.AppendLine($"\tpublic partial class {className}");
            strFile.AppendLine("\t{");
            strFile.AppendLine("\t\t#region 事件");
            strFile.AppendLine();
            strFile.Append(strCallback.ToString());
            strFile.AppendLine($"\t\t#endregion");
            strFile.AppendLine("\t}");
            strFile.AppendLine("}");

            Directory.CreateDirectory(path);
            File.WriteAllText(filePath, strFile.ToString().Replace("\r\n", "\n"), Encoding.UTF8);
            if (filePath.StartsWith("Assets/"))
            {
                AssetDatabase.ImportAsset(filePath);
            }
            return true;
        }

        private static void AutoImpErgodic(Transform transform, ref StringBuilder strCallback)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteAutoImpScript(child, ref strCallback);
                // 跳过 "m_item"
                if (child.name.StartsWith(GetUIWidgetName()))
                {
                    continue;
                }

                AutoImpErgodic(child, ref strCallback);
            }
        }

        private static void WriteAutoImpScript(Transform child, ref StringBuilder strCallback)
        {
            string varName = child.name;
            // 查找相关的规则定义
            var rule = UIScriptGeneratorSettings.GetScriptGenerateRulers()
                .Find(r => varName.StartsWith(r.uiElementRegex));

            if (rule == null)
            {
                return;
            }

            varName = GetVariableName(varName);

            if (string.IsNullOrEmpty(varName) || !HasListener(FindBoundComponent(child, rule)))
            {
                return;
            }

            switch (rule.componentName)
            {
                case UIComponentName.Button:
                    strCallback.AppendLine($"\t\tprivate partial void {GetButtonFuncName(varName)}()");
                    strCallback.AppendLine("\t\t{");
                    strCallback.AppendLine("\t\t}");
                    strCallback.AppendLine();
                    break;

                case UIComponentName.Toggle:
                    strCallback.AppendLine($"\t\tprivate partial void {GetToggleFuncName(varName)}(bool isOn)");
                    strCallback.AppendLine("\t\t{");
                    strCallback.AppendLine("\t\t}");
                    strCallback.AppendLine();
                    break;

                case UIComponentName.Slider:
                    strCallback.AppendLine($"\t\tprivate partial void {GetSliderFuncName(varName)}(float value)");
                    strCallback.AppendLine("\t\t{");
                    strCallback.AppendLine("\t\t}");
                    strCallback.AppendLine();
                    break;
            }
        }

        #endregion

        #region GenerateUIComponent

        private static Type GetComponentTypeFromEnumName(string enumName)
        {
            Type type = Type.GetType($"UnityEngine.{enumName}, UnityEngine");
            if (type != null) return type;

            type = Type.GetType($"UnityEngine.UI.{enumName}, UnityEngine.UI");
            if (type != null) return type;

            type = Type.GetType($"GameLogic.{enumName}, GameLogic");
            if (type != null) return type;

            type = Type.GetType(enumName);
            if (type != null) return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(enumName);
                if (type != null) return type;

                type = assembly.GetType($"UnityEngine.{enumName}");
                if (type != null) return type;

                type = assembly.GetType($"UnityEngine.UI.{enumName}");
                if (type != null) return type;

                type = assembly.GetType($"GameLogic.{enumName}");
                if (type != null) return type;
            }

            return null;
        }

        private static Type GetComponentTypeFromEnumName(UIComponentName enumName)
        {
            return enumName switch
            {
                UIComponentName.GameObject => typeof(GameObject),
                UIComponentName.Button => typeof(Button),
                UIComponentName.Toggle => typeof(Toggle),
                UIComponentName.Slider => typeof(Slider),
                UIComponentName.Text => typeof(Text),
                UIComponentName.Canvas => typeof(Canvas),
                UIComponentName.Image => typeof(Image),
                UIComponentName.RectTransform => typeof(RectTransform),
                UIComponentName.Transform => typeof(Transform),
                UIComponentName.AnimationCurve => typeof(AnimationCurve),
                UIComponentName.Scrollbar => typeof(Scrollbar),
                UIComponentName.ScrollRect => typeof(ScrollRect),
                UIComponentName.CanvasGroup => typeof(CanvasGroup),
                UIComponentName.InputField => typeof(InputField),
                UIComponentName.ToggleGroup => typeof(ToggleGroup),
                UIComponentName.RawImage => typeof(RawImage),
                UIComponentName.GridLayoutGroup => typeof(GridLayoutGroup),
                UIComponentName.HorizontalLayoutGroup => typeof(HorizontalLayoutGroup),
                UIComponentName.VerticalLayoutGroup => typeof(VerticalLayoutGroup),
                UIComponentName.Dropdown => typeof(Dropdown),
                UIComponentName.TMP_InputField => typeof(TMP_InputField),
                UIComponentName.TMP_Dropdown => typeof(TMP_Dropdown),
                UIComponentName.TextMeshProUGUI => typeof(TextMeshProUGUI),
                _ => null,
            };
        }

        #endregion
    }
}
