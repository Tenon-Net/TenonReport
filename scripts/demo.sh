#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
RUNTIME_DIR="${REPO_ROOT}/TestResults/demo-runtime"
STATE_FILE="${RUNTIME_DIR}/pids.env"
HOST_LOG="${RUNTIME_DIR}/host.log"
WEB_LOG="${RUNTIME_DIR}/web.log"

ACTION="start"
HOST_PORT="5189"
WEB_PORT="5173"
OPEN_BROWSER="0"

usage() {
  cat <<'EOF'
用法: ./scripts/demo.sh [start|stop|status] [--host-port 5189] [--web-port 5173] [--open]
EOF
}

if [[ $# -gt 0 && "${1}" != -* ]]; then
  ACTION="$1"
  shift
fi

while [[ $# -gt 0 ]]; do
  case "$1" in
    --host-port)
      HOST_PORT="${2:?缺少 --host-port 参数值}"
      shift 2
      ;;
    --web-port)
      WEB_PORT="${2:?缺少 --web-port 参数值}"
      shift 2
      ;;
    --open)
      OPEN_BROWSER="1"
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "未知参数: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

case "${ACTION}" in
  start|stop|status) ;;
  *)
    echo "不支持的动作: ${ACTION}" >&2
    usage >&2
    exit 2
    ;;
esac

HOST_URL="http://127.0.0.1:${HOST_PORT}"
HEALTH_URL="${HOST_URL}/api/health"
WEB_URL="http://127.0.0.1:${WEB_PORT}"

is_pid_alive() {
  local pid="${1:-}"
  [[ -n "${pid}" && "${pid}" =~ ^[0-9]+$ ]] && kill -0 "${pid}" 2>/dev/null
}

is_http_ready() {
  local url="$1"
  if command -v curl >/dev/null 2>&1; then
    curl -fsS --max-time 2 "${url}" >/dev/null 2>&1
    return $?
  elif command -v wget >/dev/null 2>&1; then
    wget -q -T 2 -O /dev/null "${url}" >/dev/null 2>&1
    return $?
  elif command -v python3 >/dev/null 2>&1; then
    python3 -c "import urllib.request,sys; urllib.request.urlopen(sys.argv[1], timeout=2)" "${url}" >/dev/null 2>&1
    return $?
  else
    echo "缺少 curl / wget / python3，无法执行 HTTP 健康检查。" >&2
    return 1
  fi
}

is_port_busy() {
  local port="$1"
  if command -v ss >/dev/null 2>&1; then
    ss -ltn "( sport = :${port} )" 2>/dev/null | grep -q LISTEN
    return $?
  elif command -v lsof >/dev/null 2>&1; then
    lsof -iTCP:"${port}" -sTCP:LISTEN -P -n >/dev/null 2>&1
    return $?
  else
    is_http_ready "http://127.0.0.1:${port}"
    return $?
  fi
}

# 终止指定进程及其子进程；优先按进程组终止（setsid 启动时 PGID == PID），
# 在无 setsid 的环境（如 macOS）回退使用 pkill -P 递归清理子进程。
stop_group() {
  local pid="${1:-}"
  if ! is_pid_alive "${pid}"; then
    return 0
  fi

  local has_pgid=0
  if command -v setsid >/dev/null 2>&1; then
    has_pgid=1
  fi

  if [[ "${has_pgid}" -eq 1 ]]; then
    kill -TERM -- "-${pid}" 2>/dev/null || kill -TERM "${pid}" 2>/dev/null || true
  else
    if command -v pkill >/dev/null 2>&1; then
      pkill -TERM -P "${pid}" 2>/dev/null || true
    fi
    kill -TERM "${pid}" 2>/dev/null || true
  fi

  local i
  for i in $(seq 1 20); do
    if ! is_pid_alive "${pid}"; then
      return 0
    fi
    sleep 0.25
  done

  if [[ "${has_pgid}" -eq 1 ]]; then
    kill -KILL -- "-${pid}" 2>/dev/null || kill -KILL "${pid}" 2>/dev/null || true
  else
    if command -v pkill >/dev/null 2>&1; then
      pkill -KILL -P "${pid}" 2>/dev/null || true
    fi
    kill -KILL "${pid}" 2>/dev/null || true
  fi
}

# 轮询等待目标服务通过健康检查；若进程提前退出或超时则打印日志并清理退出。
wait_service_ready() {
  local label="$1"
  local pid="$2"
  local url="$3"
  local max_attempts="$4"
  local log_file="$5"

  local i
  for i in $(seq 1 "${max_attempts}"); do
    if ! is_pid_alive "${pid}"; then
      show_log_tail "${label} log" "${log_file}"
      echo "错误: ${label}提前退出。" >&2
      return 1
    fi
    if is_http_ready "${url}"; then
      return 0
    fi
    sleep 0.5
  done

  show_log_tail "${label} log" "${log_file}"
  echo "错误: 等待${label}就绪超时 (${url})。" >&2
  return 1
}

spawn_detached() {
  local log_file="$1"
  shift
  if command -v setsid >/dev/null 2>&1; then
    setsid "$@" >"${log_file}" 2>&1 < /dev/null &
  else
    nohup "$@" >"${log_file}" 2>&1 < /dev/null &
  fi
  echo $!
}

show_log_tail() {
  local label="$1"
  local file="$2"
  if [[ -f "${file}" ]]; then
    echo "---- ${label} (${file}) ----" >&2
    tail -n 25 "${file}" >&2 || true
  fi
}

open_url() {
  local url="$1"
  if command -v xdg-open >/dev/null 2>&1; then
    xdg-open "${url}" >/dev/null 2>&1 &
  elif command -v open >/dev/null 2>&1; then
    open "${url}" >/dev/null 2>&1 &
  fi
}

load_state() {
  HOST_PID=""
  WEB_PID=""
  STATE_HOST_PORT="${HOST_PORT}"
  STATE_WEB_PORT="${WEB_PORT}"
  STARTED_AT=""
  if [[ -f "${STATE_FILE}" ]]; then
    # shellcheck disable=SC1090
    source "${STATE_FILE}"
  fi
}

do_stop() {
  load_state
  local stopped=0

  if is_pid_alive "${WEB_PID}"; then
    stop_group "${WEB_PID}"
    stopped=1
  fi
  if is_pid_alive "${HOST_PID}"; then
    stop_group "${HOST_PID}"
    stopped=1
  fi

  rm -f "${STATE_FILE}"
  sleep 0.5

  if is_port_busy "${STATE_HOST_PORT}" || is_port_busy "${STATE_WEB_PORT}"; then
    echo "警告: 端口 ${STATE_HOST_PORT} 或 ${STATE_WEB_PORT} 仍有非本脚本管理的进程占用。" >&2
    exit 1
  fi

  if [[ "${stopped}" -eq 1 ]]; then
    echo "已停止 TenonReport 示例前后端服务（端口 ${STATE_HOST_PORT} / ${STATE_WEB_PORT} 已释放）。"
  else
    echo "TenonReport 示例服务当前未运行（端口 ${STATE_HOST_PORT} / ${STATE_WEB_PORT} 空闲）。"
  fi
}

do_status() {
  load_state
  local h_status="未运行"
  local w_status="未运行"
  if is_http_ready "http://127.0.0.1:${STATE_HOST_PORT}/api/health"; then
    h_status="运行中"
  fi
  if is_http_ready "http://127.0.0.1:${STATE_WEB_PORT}"; then
    w_status="运行中"
  fi

  echo "后端宿主 (http://127.0.0.1:${STATE_HOST_PORT}) : ${h_status}"
  echo "前端页面 (http://127.0.0.1:${STATE_WEB_PORT}) : ${w_status}"
  if [[ -n "${HOST_PID}" || -n "${WEB_PID}" ]]; then
    echo "记录 PID : host=${HOST_PID:-none}, web=${WEB_PID:-none}, startedAt=${STARTED_AT:-unknown}"
  fi
}

do_start() {
  if is_http_ready "${HEALTH_URL}" && is_http_ready "${WEB_URL}"; then
    echo "TenonReport 示例服务已在运行："
    echo "  前端页面: ${WEB_URL}"
    echo "  后端健康: ${HEALTH_URL}"
    if [[ "${OPEN_BROWSER}" -eq 1 ]]; then
      open_url "${WEB_URL}"
    fi
    return 0
  fi

  if is_port_busy "${HOST_PORT}"; then
    echo "错误: 后端端口 ${HOST_PORT} 已被占用。请先运行 ./scripts/demo.sh stop 或指定 --host-port。" >&2
    exit 1
  fi
  if is_port_busy "${WEB_PORT}"; then
    echo "错误: 前端端口 ${WEB_PORT} 已被占用。请先运行 ./scripts/demo.sh stop 或指定 --web-port。" >&2
    exit 1
  fi

  mkdir -p "${RUNTIME_DIR}"
  rm -f "${HOST_LOG}" "${WEB_LOG}"

  local host_pid=""
  local web_pid=""

  cleanup_on_error() {
    if [[ -n "${web_pid}" ]]; then stop_group "${web_pid}"; fi
    if [[ -n "${host_pid}" ]]; then stop_group "${host_pid}"; fi
  }
  trap cleanup_on_error ERR

  echo "[1/2] 启动 .NET 10 示例宿主 (${HOST_URL}) ..."
  host_pid="$(cd "${REPO_ROOT}" && spawn_detached "${HOST_LOG}" dotnet run --project "${REPO_ROOT}/samples/TenonReport.Sample.Host/TenonReport.Sample.Host.csproj" --no-launch-profile --urls "${HOST_URL}")"

  if ! wait_service_ready "后端宿主" "${host_pid}" "${HEALTH_URL}" 180 "${HOST_LOG}"; then
    cleanup_on_error
    exit 1
  fi

  echo "[2/2] 启动 Vue 3 示例前端 (${WEB_URL}) ..."
  web_pid="$(cd "${REPO_ROOT}" && TENON_HOST_URL="${HOST_URL}" spawn_detached "${WEB_LOG}" npm run dev --workspace=tenon-report-sample-web -- --host 127.0.0.1 --port "${WEB_PORT}" --strictPort)"

  if ! wait_service_ready "前端开发服务器" "${web_pid}" "${WEB_URL}" 120 "${WEB_LOG}"; then
    cleanup_on_error
    exit 1
  fi

  trap - ERR

  cat >"${STATE_FILE}" <<EOF
HOST_PID=${host_pid}
WEB_PID=${web_pid}
STATE_HOST_PORT=${HOST_PORT}
STATE_WEB_PORT=${WEB_PORT}
STARTED_AT=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
EOF

  echo ""
  echo "TenonReport 示例已就绪！"
  echo "  前端页面: ${WEB_URL}"
  echo "  后端健康: ${HEALTH_URL}"
  echo "  日志目录: ${RUNTIME_DIR}"
  echo "  停止命令: ./scripts/demo.sh stop  （或 ./stop-demo.sh）"

  if [[ "${OPEN_BROWSER}" -eq 1 ]]; then
    open_url "${WEB_URL}"
  fi
}

case "${ACTION}" in
  start)  do_start ;;
  stop)   do_stop ;;
  status) do_status ;;
esac
