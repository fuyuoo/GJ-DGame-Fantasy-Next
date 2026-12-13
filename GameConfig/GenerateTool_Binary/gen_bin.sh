#!/bin/bash
# 用法：gen_bin.sh <client|server|all> <standard|lazyload>
# all 先客户端后服务端，任一端失败即非零退出。

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
cd "${SCRIPT_DIR}"
echo "当前目录: $(pwd)"

usage() {
    echo "用法: gen_bin.sh <client|server|all> <standard|lazyload>" >&2
    exit 1
}

GEN_SIDE="$1"
case "${GEN_SIDE}" in
    client|server|all) ;;
    *) usage ;;
esac
case "$2" in
    standard) TEMPLATE_SUFFIX="" ;;
    lazyload) TEMPLATE_SUFFIX="_LazyLoad" ;;
    *) usage ;;
esac

if [ ! -f "${SCRIPT_DIR}/path_define.sh" ]; then
    echo "找不到路径定义: ${SCRIPT_DIR}/path_define.sh" >&2
    exit 1
fi
source "${SCRIPT_DIR}/path_define.sh"

# 桥接文件：先建目标目录，再非交互复制单个文件
copy_bridge() {
    mkdir -p "$(dirname "$2")" && cp -f "$1" "$2" || {
        echo "桥接文件复制失败: $1 -> $2" >&2
        return 1
    }
}

export_client() {
    copy_bridge "${CONF_ROOT}/CustomTemplate/Client/Bin/ConfigSystem.cs" \
        "${WORKSPACE}/GameUnity/Assets/Scripts/HotFix/GameProto/ConfigSystem.cs" || return 1
    copy_bridge "${CONF_ROOT}/CustomTemplate/Client/Bin/ExternalTypeUtil.cs" \
        "${WORKSPACE}/GameUnity/Assets/Scripts/HotFix/GameProto/ExternalTypeUtil.cs" || return 1

    # 前置：把含 #xxx-xxx sheet 的表拆成独立 # 文件，供 Luban 原生 auto-import 成表
    # python "${CONF_ROOT}/Tools/split_sheets.py" --datas "${CONF_ROOT}/Datas"

    dotnet "${LUBAN_DLL}" \
        -t client \
        -c cs-bin \
        -d bin \
        -d json \
        --conf "${CONF_ROOT}/luban.conf" \
        --strict \
        --customTemplateDir "${CONF_ROOT}/CustomTemplate/Client/CustomTemplate_Client${TEMPLATE_SUFFIX}" \
        -x tableImporter.name=default \
        -x code.lineEnding=lf \
        -x data.lineEnding=lf \
        -x outputCodeDir="${CLIENT_CODE_OUTPATH}" \
        -x bin.outputDataDir="${CLIENT_BIN_DATA_OUTPATH}" \
        -x json.outputDataDir="${CLIENT_JSON_DATA_OUTPATH}" \
        -x outputSaver.bin.cleanUpOutputDir=1 \
        -x outputSaver.json.cleanUpOutputDir=1 \
        -x outputSaver.cs-bin.cleanUpOutputDir=1
    local status=$?

    # 后置：清理本次生成的临时拆分文件，保持 Datas 干净
    # python "${CONF_ROOT}/Tools/split_sheets.py" --datas "${CONF_ROOT}/Datas" --clean

    return ${status}
}

export_server() {
    copy_bridge "${CONF_ROOT}/CustomTemplate/Server/Bin/ConfigSystem.cs" \
        "${WORKSPACE}/GameServer/Server/Entity/Generate/ConfigSystem.cs" || return 1

    dotnet "${LUBAN_DLL}" \
        -t server \
        -c cs-bin \
        -d bin \
        -d json \
        --conf "${CONF_ROOT}/luban.conf" \
        --strict \
        --customTemplateDir "${CONF_ROOT}/CustomTemplate/Server/CustomTemplate_Server${TEMPLATE_SUFFIX}" \
        -x tableImporter.name=default \
        -x code.lineEnding=lf \
        -x data.lineEnding=lf \
        -x outputCodeDir="${SERVER_CODE_OUTPATH}" \
        -x bin.outputDataDir="${SERVER_BIN_DATA_OUTPATH}" \
        -x json.outputDataDir="${SERVER_JSON_DATA_OUTPATH}" \
        -x outputSaver.bin.cleanUpOutputDir=1 \
        -x outputSaver.json.cleanUpOutputDir=1 \
        -x outputSaver.cs-bin.cleanUpOutputDir=1
}

GEN_EXIT_CODE=0
if [ "${GEN_SIDE}" != "server" ]; then
    export_client || { echo "客户端导表失败" >&2; GEN_EXIT_CODE=1; }
fi
if [ "${GEN_SIDE}" != "client" ]; then
    export_server || { echo "服务端导表失败" >&2; GEN_EXIT_CODE=1; }
fi
exit ${GEN_EXIT_CODE}
