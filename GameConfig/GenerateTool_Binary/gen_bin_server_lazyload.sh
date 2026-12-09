#!/bin/bash

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
cd "${SCRIPT_DIR}"
echo "当前目录: $(pwd)"

if [ ! -f "${SCRIPT_DIR}/path_define.sh" ]; then
    echo "找不到路径定义: ${SCRIPT_DIR}/path_define.sh" >&2
    exit 1
fi
source "${SCRIPT_DIR}/path_define.sh"

cp -R "${CONF_ROOT}/CustomTemplate/Server/Bin/ConfigSystem.cs" \
   "${WORKSPACE}/GameServer/Server/Entity/Generate/ConfigSystem.cs"

dotnet "${LUBAN_DLL}" \
    -t server \
    -c cs-bin \
    -d bin \
    -d json \
    --conf "${CONF_ROOT}/luban.conf" \
    --customTemplateDir "${CONF_ROOT}/CustomTemplate/Server/CustomTemplate_Server_LazyLoad" \
    -x tableImporter.name=default \
    -x code.lineEnding=lf \
    -x data.lineEnding=lf \
    -x outputCodeDir="${SERVER_CODE_OUTPATH}" \
    -x bin.outputDataDir="${SERVER_BIN_DATA_OUTPATH}" \
    -x json.outputDataDir="${SERVER_JSON_DATA_OUTPATH}" \
    -x outputSaver.bin.cleanUpOutputDir=1 \
    -x outputSaver.json.cleanUpOutputDir=1 \
    -x outputSaver.cs-bin.cleanUpOutputDir=1

GEN_EXIT_CODE=$?

exit ${GEN_EXIT_CODE}
