#!/usr/bin/env bash

# 编译并运行一组测试。
#
# 参数：编译器路径、输出目录、测试名，以及其余传给 vbc 的参数。
# 编译产物会在每轮编译前删除，并且只有本轮编译成功、确实生成了 EXE 才会执行，
# 防止编译器失败时误运行上一次留下的旧程序。
to_compiler_path() {
    local Target="$1"
    if command -v cygpath >/dev/null 2>&1; then
        cygpath -m "$Target"
    else
        printf '%s\n' "$Target"
    fi
}

run_compiled_test() {
    local Compiler="$1"
    local OutDir="$2"
    local Name="$3"
    shift 3

    local Exe="$OutDir/$Name.exe"
    local Log="$OutDir/$Name.compile.log"
    local CompileStatus=0
    local RunStatus=0
    local Filtered=""

    mkdir -p "$OutDir"
    rm -f -- "$Exe" "$Log"

    "$Compiler" /nologo /target:exe /out:"$(to_compiler_path "$Exe")" \
        /r:System.dll /r:System.Core.dll \
        /imports:System,System.IO,System.IO.Compression,System.Text,System.Text.RegularExpressions,System.Collections.Generic \
        "$@" >"$Log" 2>&1 || CompileStatus=$?

    # 日志过滤只负责让输出更好读，不参与编译成败判断。
    if [ -s "$Log" ]; then
        Filtered="$(grep -E "error|warning" "$Log" || true)"
        if [ -n "$Filtered" ]; then
            printf '%s\n' "$Filtered" >&2
        elif [ "$CompileStatus" -ne 0 ]; then
            cat "$Log" >&2
        fi
    fi

    if [ "$CompileStatus" -ne 0 ]; then
        echo "测试代码编译失败：$Name（编译器退出码 $CompileStatus）" >&2
        rm -f -- "$Exe" "$Log"
        return 1
    fi
    if [ ! -f "$Exe" ]; then
        echo "测试代码编译失败：$Name（编译器返回成功，但未生成测试程序）" >&2
        rm -f -- "$Log"
        return 1
    fi

    rm -f -- "$Log"
    "$Exe" || RunStatus=$?
    if [ "$RunStatus" -ne 0 ]; then
        echo "测试程序失败：$Name（退出码 $RunStatus）" >&2
        return 1
    fi
    return 0
}
