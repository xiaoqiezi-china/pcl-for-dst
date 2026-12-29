#!/usr/bin/env bash

# tests/harness.sh 的隔离回归测试。
# 用法：bash tests/HarnessTests.sh /path/to/vbc.exe
set -u

if [ "$#" -lt 1 ] || [ ! -f "$1" ]; then
    echo "用法：bash tests/HarnessTests.sh /path/to/vbc.exe" >&2
    exit 2
fi

VBC="$1"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=harness.sh
. "$SCRIPT_DIR/harness.sh"

Work="$(mktemp -d)"
cleanup() {
    rm -rf -- "$Work"
}
trap cleanup EXIT

compile_helper() {
    local Source="$1"
    local Target="$2"
    "$VBC" /nologo /target:exe \
        /out:"$(to_compiler_path "$Target")" \
        "$(to_compiler_path "$Source")" >/dev/null 2>&1
}

# 构造真实可执行程序，用来证明成功分支确实运行的是“本轮新程序”而不是旧程序。
cat >"$Work/New.vb" <<'EOF'
Module Program
    Sub Main()
        Console.WriteLine("NEW_RAN")
    End Sub
End Module
EOF
cat >"$Work/Old.vb" <<'EOF'
Module Program
    Sub Main()
        Console.WriteLine("OLD_RAN")
    End Sub
End Module
EOF
cat >"$Work/Fail.vb" <<'EOF'
Module Program
    Sub Main()
        Environment.Exit(23)
    End Sub
End Module
EOF

compile_helper "$Work/New.vb" "$Work/New.exe" || exit 1
compile_helper "$Work/Old.vb" "$Work/Old.exe" || exit 1
compile_helper "$Work/Fail.vb" "$Work/Fail.exe" || exit 1

cat >"$Work/mock-fail-no-diag.sh" <<'EOF'
#!/usr/bin/env bash
exit 9
EOF
cat >"$Work/mock-fail-with-diag.sh" <<'EOF'
#!/usr/bin/env bash
echo "error BC9999: simulated compiler failure" >&2
exit 7
EOF
cat >"$Work/mock-success.sh" <<'EOF'
#!/usr/bin/env bash
Out=""
for Arg in "$@"; do
    case "$Arg" in
        /out:*) Out="${Arg#/out:}" ;;
    esac
done
[ -n "$Out" ] || exit 3
cp "$MOCK_HELPER_EXE" "$Out" || exit 4
EOF
chmod +x "$Work"/mock-*.sh

Failures=0
check() {
    local Label="$1"
    shift
    if "$@"; then
        echo "  [通过] $Label"
    else
        echo "  [失败] $Label" >&2
        Failures=$((Failures + 1))
    fi
}

expect_compile_failure_without_running() {
    local Compiler="$1"
    local ActualStatus=0
    local Output=""

    mkdir -p "$Work/out"
    cp "$Work/Old.exe" "$Work/out/Case.exe"
    Output="$(run_compiled_test "$Compiler" "$Work/out" "Case" Something.vb 2>"$Work/err.log")" || ActualStatus=$?
    [ "$ActualStatus" -ne 0 ] || return 1
    case "$Output" in
        *OLD_RAN*|*NEW_RAN*) return 1 ;;
    esac
    [ ! -f "$Work/out/Case.exe" ]
}

expect_success_runs_new_exe() {
    local ActualStatus=0
    local Output=""

    mkdir -p "$Work/out"
    cp "$Work/Old.exe" "$Work/out/Case.exe"
    Output="$(MOCK_HELPER_EXE="$Work/New.exe" run_compiled_test "$Work/mock-success.sh" "$Work/out" "Case" Something.vb)" || ActualStatus=$?
    [ "$ActualStatus" -eq 0 ] || return 1
    [ "$Output" = "NEW_RAN" ]
}

expect_nonzero_test_is_failure() {
    local ActualStatus=0

    mkdir -p "$Work/out"
    Output="$(MOCK_HELPER_EXE="$Work/Fail.exe" run_compiled_test "$Work/mock-success.sh" "$Work/out" "Case" Something.vb 2>/dev/null)" || ActualStatus=$?
    [ "$ActualStatus" -ne 0 ]
}

echo "=== 测试脚本可靠性 ==="
check "编译器失败且无诊断时不运行旧 EXE" \
    expect_compile_failure_without_running "$Work/mock-fail-no-diag.sh"
check "编译器失败且有诊断时不运行旧 EXE" \
    expect_compile_failure_without_running "$Work/mock-fail-with-diag.sh"
check "编译器成功但静默时运行本轮新 EXE" \
    expect_success_runs_new_exe
check "测试程序非零退出会使该组测试失败" \
    expect_nonzero_test_is_failure

if [ "$Failures" -ne 0 ]; then
    echo "测试脚本可靠性回归失败：$Failures 项" >&2
    exit 1
fi
echo "测试脚本可靠性回归全部通过"
