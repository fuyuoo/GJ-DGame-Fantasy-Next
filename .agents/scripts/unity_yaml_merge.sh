#!/usr/bin/env bash
# git 合并驱动：用 Unity 自带的 UnityYAMLMerge（Smart Merge）按对象结构合并 Prefab 与场景。
# 用法（git 配置 merge.unityyamlmerge.driver）：bash .agents/scripts/unity_yaml_merge.sh %O %A %B %P
#
# git 交给驱动的是没有扩展名的临时文件，UnityYAMLMerge 认不出类型就会去开图形界面的备用工具并挂住，
# 所以先复制成带原扩展名的文件再合并。真冲突时 UnityYAMLMerge 退出非 0，本脚本保留 %A（我方版本）不动并返回 1，
# git 把文件标为冲突；它写出的文件没有冲突标记，不能直接 git add，按 matt-workflow「开发线」处理。
# 工具路径：环境变量 DGAME_UNITY_YAML_MERGE，否则按 ProjectVersion.txt 的版本在 Unity 默认与 Hub 安装目录里找。
set -u
base=$1 ours=$2 theirs=$3 path=$4

tool=${DGAME_UNITY_YAML_MERGE:-}
if [ -z "$tool" ]; then
    version=$(sed -n 's/^m_EditorVersion: //p' GameUnity/ProjectSettings/ProjectVersion.txt 2>/dev/null | tr -d '\r')
    for dir in "/c/Program Files/Unity $version" "/c/Program Files/Unity/Hub/Editor/$version"; do
        [ -f "$dir/Editor/Data/Tools/UnityYAMLMerge.exe" ] && tool="$dir/Editor/Data/Tools/UnityYAMLMerge.exe" && break
    done
fi
if [ -z "$tool" ] || [ ! -f "$tool" ]; then
    echo "unity_yaml_merge: 找不到 UnityYAMLMerge.exe（Unity ${version:-?}），按冲突处理 $path" >&2
    exit 1
fi

ext=${path##*.}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp "$base" "$work/base.$ext"
cp "$theirs" "$work/theirs.$ext"
cp "$ours" "$work/ours.$ext"

timeout 120 "$tool" merge -p --fallback none "$work/base.$ext" "$work/theirs.$ext" "$work/ours.$ext" "$work/merged.$ext" \
    < /dev/null > "$work/log.txt" 2>&1
code=$?
if [ $code -eq 0 ] && [ -s "$work/merged.$ext" ]; then
    cp "$work/merged.$ext" "$ours"
    echo "unity_yaml_merge: $path 已按 Smart Merge 合并" >&2
    exit 0
fi
echo "unity_yaml_merge: $path 有 Smart Merge 解不开的冲突（退出码 $code），保留我方版本：" >&2
grep -E '^(Left|Right) ' "$work/log.txt" >&2
exit 1
