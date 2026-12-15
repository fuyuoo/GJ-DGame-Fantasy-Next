using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        #region BindingPlan

        /// <summary>
        /// 一个绑定组件的绑定计划：对 Root 子树按层级顺序只推导一次（跳过 m_item 模板的子树）。
        /// 生成文件、剪贴板与首次实现桩都从它渲染（<see cref="RenderGenFile"/>、<see cref="RenderClipboard"/>、<see cref="RenderStub"/>）。
        /// 节点缺前缀要求的组件、字段重名记进 Errors，该节点不进 Entries；Entries 的下标即组件列表序号。
        /// </summary>
        public sealed class BindingPlan
        {
            public Transform Root { get; }
            public string Label { get; }
            public IReadOnlyList<BindingEntry> Entries { get; }
            public IReadOnlyList<string> Errors { get; }

            internal BindingPlan(Transform root, string label, IReadOnlyList<BindingEntry> entries, IReadOnlyList<string> errors)
            {
                Root = root;
                Label = label;
                Entries = entries;
                Errors = errors;
            }

            /// <summary>按序号排列的组件列表，即 UIBindComponent 的 m_components。</summary>
            public List<Component> Components => Entries.Select(entry => entry.Component).ToList();

            /// <summary>有 TMP 字段时生成文件才写 using TMPro。</summary>
            public bool UsesTmp => Entries.Any(entry => entry.Rule.componentName is UIComponentName.TextMeshProUGUI
                or UIComponentName.TMP_InputField or UIComponentName.TMP_Dropdown);
        }

        /// <summary>计划里的一个节点：命中的规则、字段名、组件类型与引用、回调（不监听时为 null）。</summary>
        public sealed class BindingEntry
        {
            public Transform Node { get; }
            public UIScriptGenerateRuler Rule { get; }
            public string FieldName { get; }
            public string ComponentName => Rule.componentName.ToString();
            public Component Component { get; }
            public BindingCallback Callback { get; }
            public bool HasListener => Callback != null;

            internal BindingEntry(Transform node, UIScriptGenerateRuler rule, string fieldName, Component component, BindingCallback callback)
            {
                Node = node;
                Rule = rule;
                FieldName = fieldName;
                Component = component;
                Callback = callback;
            }
        }

        /// <summary>控件回调：生成文件写监听注册与声明，实现桩写带空方法体的实现，签名只在 <see cref="Signature"/> 拼。</summary>
        public sealed class BindingCallback
        {
            /// <summary>控件上的事件成员，如 onClick、onValueChanged。</summary>
            public string Event { get; }
            public string Name { get; }
            public string Parameters { get; }
            /// <summary>UniTask 变体只改按钮：异步回调与 UniTask.UnityAction 注册。</summary>
            public bool UniTaskAware { get; }

            internal BindingCallback(string @event, string name, string parameters, bool uniTaskAware)
            {
                Event = @event;
                Name = name;
                Parameters = parameters;
                UniTaskAware = uniTaskAware;
            }

            public string Signature(bool isUniTask) =>
                $"private partial {(isUniTask && UniTaskAware ? "UniTaskVoid" : "void")} {Name}({Parameters})";

            public string Listener(bool isUniTask) => isUniTask && UniTaskAware ? $"UniTask.UnityAction({Name})" : Name;
        }

        /// <summary>推导 root 的绑定计划，不写任何东西；label 用于报错（Prefab 路径或根节点名）。</summary>
        public static BindingPlan PlanBinding(Transform root, string label)
        {
            CheckVariableNames();
            var entries = new List<BindingEntry>();
            var errors = new List<string>();
            CollectBindings(root, root, label, entries, errors, new HashSet<string>());
            return new BindingPlan(root, label, entries, errors);
        }

        private static void CollectBindings(Transform root, Transform transform, string label, List<BindingEntry> entries,
            List<string> errors, HashSet<string> fields)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                var entry = PlanEntry(root, child, label, errors, fields);
                if (entry != null)
                {
                    entries.Add(entry);
                }
                // 跳过 "m_item" 子树：模板有自己的绑定组件
                if (child.name.StartsWith(GetUIWidgetName()))
                {
                    continue;
                }

                CollectBindings(root, child, label, entries, errors, fields);
            }
        }

        private static BindingEntry PlanEntry(Transform root, Transform child, string label, List<string> errors, HashSet<string> fields)
        {
            // 查找相关的规则定义
            var rule = UIScriptGeneratorSettings.GetScriptGenerateRulers()
                .Find(r => child.name.StartsWith(r.uiElementRegex));
            if (rule == null)
            {
                return null;
            }

            string varName = GetVariableName(child.name);
            if (string.IsNullOrEmpty(varName))
            {
                return null;
            }

            string where = $"{label} 节点 {GetNodePath(child)}";
            var component = FindBoundComponent(child, rule);
            if (component == null)
            {
                errors.Add($"{where}：名字前缀 {rule.uiElementRegex} 要求组件 {rule.componentName}，节点上没有");
                return null;
            }
            if (!fields.Add(varName))
            {
                errors.Add($"{where}：字段 {varName} 在 {GetNodePath(root)} 的绑定里重名");
                return null;
            }

            return new BindingEntry(child, rule, varName, component, HasListener(component) ? Callback(rule, varName) : null);
        }

        private static BindingCallback Callback(UIScriptGenerateRuler rule, string varName) => rule.componentName switch
        {
            UIComponentName.Button => new BindingCallback("onClick", GetButtonFuncName(varName).ToString(), string.Empty, true),
            UIComponentName.Toggle => new BindingCallback("onValueChanged", GetToggleFuncName(varName).ToString(), "bool isOn", false),
            UIComponentName.Slider => new BindingCallback("onValueChanged", GetSliderFuncName(varName).ToString(), "float value", false),
            _ => null,
        };

        /// <summary>
        /// 是否生成监听与回调：按钮、开关总是生成；滑条看读取到的 Prefab 里序列化的 interactable，关闭表示只由代码设值，
        /// 只生成字段。运行时禁用、父级 CanvasGroup 与节点激活都不参与判定。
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

        /// <summary>计划有错误时抛出，生成绑定与实现桩共用同一报错。</summary>
        private static void ThrowIfErrors(IReadOnlyCollection<string> errors)
        {
            if (errors.Count > 0)
            {
                throw new InvalidOperationException($"生成绑定失败，未写任何文件：\n{string.Join("\n", errors)}");
            }
        }

        #endregion

        #region Render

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

        /// <summary>生成文件 _Gen.g.cs 的内容：带监听的标准变体，类名与 UI 类型取自绑定组件设置。</summary>
        public static string RenderGenFile(BindingPlan plan, BindSettings settings) =>
            RenderScript(plan, true, false, settings.ClassName, settings.UITypeName);

        /// <summary>剪贴板代码：类名取根节点名（m_item 模板去前缀、继承 UIWidget，其余继承 UIWindow）。</summary>
        public static string RenderClipboard(BindingPlan plan, bool includeListener, bool isUniTask)
        {
            var widgetPrefix = GetUIWidgetName();
            bool isWidget = plan.Root.name.StartsWith(widgetPrefix);
            string className = isWidget ? plan.Root.name.Replace(widgetPrefix, string.Empty) : plan.Root.name;
            return RenderScript(plan, includeListener, isUniTask, className, isWidget ? "UIWidget" : "UIWindow");
        }

        /// <summary>首次实现桩：每个回调一份带空方法体的实现（不分 UniTask）。</summary>
        public static string RenderStub(BindingPlan plan, string className)
        {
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
            foreach (var callback in plan.Entries.Select(entry => entry.Callback).Where(callback => callback != null))
            {
                strFile.AppendLine($"\t\t{callback.Signature(false)}");
                strFile.AppendLine("\t\t{");
                strFile.AppendLine("\t\t}");
                strFile.AppendLine();
            }
            strFile.AppendLine($"\t\t#endregion");
            strFile.AppendLine("\t}");
            strFile.AppendLine("}");
            return strFile.ToString().Replace("\r\n", "\n");
        }

        /// <summary>_Gen 代码：includeListener 为 false 时只省文件头与回调声明，监听注册照旧。返回的代码用 LF 换行。</summary>
        private static string RenderScript(BindingPlan plan, bool includeListener, bool isUniTask, string className, string uiTypeName)
        {
            var strVar = new StringBuilder();
            var strBind = new StringBuilder();
            var strOnCreate = new StringBuilder();
            var strCallback = new StringBuilder();
            strVar.AppendLine($"\t\tprivate UIBindComponent m_bindComponent;");
            strBind.AppendLine($"\t\t\tm_bindComponent = gameObject.GetComponent<UIBindComponent>();");
            for (int index = 0; index < plan.Entries.Count; index++)
            {
                var entry = plan.Entries[index];
                string varName = entry.FieldName, componentName = entry.ComponentName;
                strVar.AppendLine($"\t\tprivate {componentName} {varName};");
                if (entry.Rule.componentName == UIComponentName.GameObject)
                {
                    strBind.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<RectTransform>({index}).gameObject;");
                }
                else if (entry.Rule.isUIWidget)
                {
                    strBind.AppendLine($"\t\t\t{varName} = CreateWidget<{componentName}>(m_bindComponent.GetComponent<RectTransform>({index}).gameObject);");
                }
                else
                {
                    strBind.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<{componentName}>({index});");
                }

                if (entry.Callback != null)
                {
                    strOnCreate.AppendLine($"\t\t\t{varName}.{entry.Callback.Event}.AddListener({entry.Callback.Listener(isUniTask)});");
                    strCallback.AppendLine($"\t\t{entry.Callback.Signature(isUniTask)};");
                    strCallback.AppendLine();
                }
            }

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
                if (plan.UsesTmp)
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
            strFile.AppendLine(strVar.ToString());
            strFile.AppendLine("\t\tprotected override void ScriptGenerator()");
            strFile.AppendLine("\t\t{");
            strFile.Append(strBind.ToString());
            strFile.Append(strOnCreate.ToString());
            strFile.AppendLine("\t\t}");
            strFile.AppendLine();
            strFile.Append($"\t\t#endregion");
            strFile.AppendLine();

            if (includeListener)
            {
                strFile.AppendLine();
                strFile.AppendLine("\t\t#region 事件");
                strFile.AppendLine();
                strFile.Append(strCallback.ToString());
                strFile.AppendLine($"\t\t#endregion");
                strFile.AppendLine("\t}");
                strFile.AppendLine("}");
            }

            return strFile.ToString().Replace("\r\n", "\n");
        }

        #endregion

        #region Clipboard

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
        /// 剪贴板代码的内容（<see cref="RenderClipboard"/>）。场景里的 Prefab 实例按源 Prefab 的对应节点生成，与写文件读同一份。
        /// 节点问题记进 Console，不中断。
        /// </summary>
        public static string ClipboardScript(Transform root, bool includeListener, bool isUniTask)
        {
            root = BindingSource(root);
            var plan = PlanBinding(root, root.name);
            foreach (var error in plan.Errors)
            {
                Debug.LogError(error, root);
            }
            return RenderClipboard(plan, includeListener, isUniTask);
        }

        #endregion

        #region GenerateImpCSharp

        /// <summary>
        /// 实现类不存在时写出首次实现桩（<see cref="RenderStub"/>），已存在或缺类名、实现路径时不写，返回 false。
        /// 读与 <see cref="GenerateBindings(UIBindComponent)"/> 同一份绑定源：场景实例取源 Prefab 里的对应组件，类名与路径也从那里取。
        /// 计划有缺组件、字段重名时抛出与生成绑定相同的错误，不写文件。
        /// </summary>
        public static bool GenerateImpCSharpScript(UIBindComponent bind)
        {
            var source = BindingSource(bind.transform).GetComponent<UIBindComponent>();
            return WriteStub(source, BindSettings.Read(source));
        }

        private static bool WriteStub(UIBindComponent source, BindSettings settings)
        {
            string path = settings.ImpCodePath?.Replace("\\", "/");
            if (string.IsNullOrEmpty(settings.ClassName) || string.IsNullOrEmpty(path))
            {
                return false;
            }
            var filePath = Path.Combine(path, $"{settings.ClassName}.cs").Replace("\\", "/");
            if (File.Exists(filePath))
            {
                return false;
            }

            var plan = PlanBinding(source.transform, BindingLabel(source));
            ThrowIfErrors(plan.Errors);
            Directory.CreateDirectory(path);
            File.WriteAllText(filePath, RenderStub(plan, settings.ClassName), Encoding.UTF8);
            if (filePath.StartsWith("Assets/"))
            {
                AssetDatabase.ImportAsset(filePath);
            }
            return true;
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
