#!/bin/bash

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
echo "当前目录: ${SCRIPT_DIR}"

GEN_EXIT_CODE=0
bash "${SCRIPT_DIR}/gen_bin_client_lazyload.sh" || { echo "客户端导表失败" >&2; GEN_EXIT_CODE=1; }
bash "${SCRIPT_DIR}/gen_bin_server_lazyload.sh" || { echo "服务端导表失败" >&2; GEN_EXIT_CODE=1; }
exit ${GEN_EXIT_CODE}
