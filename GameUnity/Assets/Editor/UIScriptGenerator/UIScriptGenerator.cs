using UnityEngine;

namespace DGame
{
    public partial class UIScriptGenerator
    {
        private static string[] s_variableNamePrefixes;
        private const string GAP = "/";
        private static readonly TextEditor s_textEditor = new TextEditor();

        /// <summary>控件回调名：字段名去掉代码风格前缀与组件名，前后加 prefix、suffix；字段名不带任何前缀时原样返回。</summary>
        private static string CallbackName(string varName, UIComponentName componentName, string prefix, string suffix)
        {
            if (string.IsNullOrEmpty(varName))
            {
                return varName;
            }
            foreach (var namePrefix in s_variableNamePrefixes)
            {
                if (varName.StartsWith(namePrefix))
                {
                    var componentPart = namePrefix + UIScriptGeneratorSettings.GetUIComponentWithoutPrefixName(componentName);
                    return $"{prefix}{varName.Replace(componentPart, string.Empty)}{suffix}";
                }
            }
            return varName;
        }

        private static string GetVariableName(string varName)
        {
            if (string.IsNullOrEmpty(varName))
            {
                return varName;
            }

            foreach (var prefix in s_variableNamePrefixes)
            {
                if (varName.StartsWith(prefix))
                {
                    varName = varName.Replace(prefix, string.Empty);
                    varName = GetComponentName(varName);
                    break;
                }
            }
            return varName;
        }

        private static string GetComponentName(string componentName)
        {
            return GetPrefixName() + componentName;
        }

        private static string GetPrefixName()
        {
            return UIScriptGeneratorSettings.GetPrefixNameByCodeStyle(UIScriptGeneratorSettings.Instance.CodeStyle);
        }

        private static string GetUIWidgetName()
        {
            return GetComponentName(UIScriptGeneratorSettings.GetUIWidgetName());
        }
    }
}
