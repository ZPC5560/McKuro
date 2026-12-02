#!/bin/bash
# 检查 ELF 产物的 GLIBC / GLIBCXX 最高符号版本需求
# 用法: ./check-linux-glibc.sh <publish目录> [GLIBC上限] [GLIBCXX上限]
# - 仅传 <publish目录>: 输出各 ELF 依赖的最高 GLIBC/GLIBCXX 版本摘要（报告模式）
# - 传入上限(例如 AlmaLinux 8 容器构建传 `2.28 3.4.25`): 超出上限时以非 0 退出（门禁模式）
set -euo pipefail

PUB_DIR="${1:-.}"
GLIBC_LIMIT="${2:-}"
GLIBCXX_LIMIT="${3:-}"

version_gt() {
  # 若 $1 > $2 返回 0
  [ "$1" != "$2" ] && [ "$(printf '%s\n%s\n' "$1" "$2" | sort -V | tail -n1)" = "$1" ]
}

echo "Checking ELF GLIBC/GLIBCXX versions in $PUB_DIR..."
FAILED=0

while IFS= read -r elf; do
  [ -n "$elf" ] || continue
  max_glibc="$(objdump -p "$elf" 2>/dev/null | grep -oE 'GLIBC_[0-9.]+' | sed 's/GLIBC_//' | sort -V | tail -n1 || true)"
  max_glibcxx="$(objdump -p "$elf" 2>/dev/null | grep -oE 'GLIBCXX_[0-9.]+' | sed 's/GLIBCXX_//' | sort -V | tail -n1 || true)"

  if [ -n "$max_glibc" ] || [ -n "$max_glibcxx" ]; then
    echo "  $elf: GLIBC=${max_glibc:-none} GLIBCXX=${max_glibcxx:-none}"
  fi

  if [ -n "$GLIBC_LIMIT" ] && [ -n "$max_glibc" ] && version_gt "$max_glibc" "$GLIBC_LIMIT"; then
    echo "::error::$elf requires GLIBC_$max_glibc (limit: $GLIBC_LIMIT)" >&2
    FAILED=1
  fi
  if [ -n "$GLIBCXX_LIMIT" ] && [ -n "$max_glibcxx" ] && version_gt "$max_glibcxx" "$GLIBCXX_LIMIT"; then
    echo "::error::$elf requires GLIBCXX_$max_glibcxx (limit: $GLIBCXX_LIMIT)" >&2
    FAILED=1
  fi
done < <(find "$PUB_DIR" -type f -exec file {} + | grep -E 'ELF|shared object' | cut -d: -f1)

if [ "$FAILED" -ne 0 ]; then
  exit 1
fi
