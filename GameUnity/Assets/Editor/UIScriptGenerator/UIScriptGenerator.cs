using UnityEngine;

namespace DGame
{
    public partial class UIScriptGenerator
    {
        private static string[] VARIABLE_NAME_REGEX;
        private const string GAP = "/";
        private static TextEditor m_textEditor = new TextEditor();

        private static object GetButtonFuncName(string varName)
        {
            if (string.IsNullOrEmpty(varName))
            {
                return varName;
            }
            for (int i = 0; i < VARIABLE_NAME_REGEX.Length; i++)
            {
                var prefix = VARIABLE_NAME_REGEX[i];
                if (varName.StartsWith(prefix))
                {
                    return $"OnClick{varName.Replace(prefix + UIScriptGeneratorSettings.GetUIComponentWithoutPrefixName(UIComponentName.Button), string.Empty)}Btn";
                }
            }
            return varName;
        }

        private static object GetToggleFuncName(string varName)
        {
            if (string.IsNullOrEmpty(varName))
            {
                return varName;
            }
            for (int i = 0; i < VARIABLE_NAME_REGEX.Length; i++)
            {
                var prefix = VARIABLE_NAME_REGEX[i];
                if (varName.StartsWith(prefix))
                {
                    return
                        $"OnToggle{varName.Replace(prefix + UIScriptGeneratorSettings.GetUIComponentWithoutPrefixName(UIComponentName.Toggle), string.Empty)}Change";
                }
            }
            return varName;
        }

        private static object GetSliderFuncName(string varName)
        {
            if (string.IsNullOrEmpty(varName))
            {
                return varName;
            }
            for (int i = 0; i < VARIABLE_NAME_REGEX.Length; i++)
            {
                var prefix = VARIABLE_NAME_REGEX[i];
                if (varName.StartsWith(prefix))
                {
                    return
                        $"OnSlider{varName.Replace(prefix + UIScriptGeneratorSettings.GetUIComponentWithoutPrefixName(UIComponentName.Slider), string.Empty)}Change";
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

            for (int i = 0; i < VARIABLE_NAME_REGEX.Length; i++)
            {
                var prefix = VARIABLE_NAME_REGEX[i];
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

        private static string GetPrefixNameByCodeStyle(UIFieldCodeStyle style)
        {
            return UIScriptGeneratorSettings.GetPrefixNameByCodeStyle(style);
        }

        private static string GetUIWidgetName()
        {
            return GetComponentName(UIScriptGeneratorSettings.GetUIWidgetName());
        }
    }
}
