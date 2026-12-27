#!/usr/bin/env bash

# 将 publish-projects.txt 中列出的项目打包并发布到本地 NuGet 源（默认 ~/.nuget/LocalNuGetSource）
# 发布成功后按 version.props 的版本创建 Git tag（v<版本>，已存在则跳过）
# 用法：./push_nupkg_local.sh [本地源目录]
# 可通过环境变量 LOCAL_NUGET_SOURCE 指定本地源目录

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
SOURCE_DIR="${1:-${LOCAL_NUGET_SOURCE:-$HOME/.nuget/LocalNuGetSource}}"
PACKAGE_DIR="$ROOT_DIR/artifacts/local"
PROJECT_LIST="$ROOT_DIR/publish-projects.txt"

if [ ! -f "$PROJECT_LIST" ]; then
    echo "❌ 未找到项目清单: $PROJECT_LIST"
    exit 1
fi

mkdir -p "$SOURCE_DIR"
rm -rf "$PACKAGE_DIR"
mkdir -p "$PACKAGE_DIR"

cd "$ROOT_DIR"

# 从 version.props 读取版本号（用于清理全局包缓存）
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT_DIR/version.props" | head -n 1)"

echo "本地 NuGet 源: $SOURCE_DIR"
echo "打包输出目录 : $PACKAGE_DIR"
echo

# 逐个打包 publish-projects.txt 中的项目
while IFS= read -r line || [ -n "$line" ]; do
    # 去掉 CR 与首尾空白
    line="${line%$'\r'}"
    project="${line#"${line%%[![:space:]]*}"}"
    project="${project%"${project##*[![:space:]]}"}"

    # 跳过空行与注释行
    [ -z "$project" ] && continue
    [[ "$project" == \#* ]] && continue

    project_file="$ROOT_DIR/src/$project/$project.csproj"
    if [ ! -f "$project_file" ]; then
        echo "❌ 项目文件不存在: $project_file"
        exit 1
    fi

    echo "打包 $project ..."
    # 项目启用了 GeneratePackageOnBuild，直接 pack 不会先 build，这里显式 build 后 --no-build 打包
    dotnet build "$project_file" -c Release --nologo -v:q
    dotnet pack "$project_file" -c Release --no-build -o "$PACKAGE_DIR" --nologo -v:q
done < "$PROJECT_LIST"

shopt -s nullglob
packages=("$PACKAGE_DIR"/*.nupkg)

if [ ${#packages[@]} -eq 0 ]; then
    echo "❌ 未生成任何 nupkg 包"
    exit 1
fi

echo
echo "发布 ${#packages[@]} 个包到本地源 ..."

for package in "${packages[@]}"; do
    filename="$(basename "$package")"
    echo "发布 $filename"

    # 本地开发允许同版本覆盖：先删除本地源中的同名旧包
    find "$SOURCE_DIR" -type f -name "$filename" -delete

    # 清理全局包缓存中的同版本包，避免消费项目 restore 时继续使用旧包
    if [ -n "$VERSION" ]; then
        stem="${filename%.nupkg}"
        if [[ "$stem" == *".$VERSION" ]]; then
            package_id="${stem%."$VERSION"}"
            rm -rf "$HOME/.nuget/packages/${package_id,,}/$VERSION"
        fi
    fi

    dotnet nuget push "$package" --source "$SOURCE_DIR"
done

echo
echo "✅ 发布完成，共 ${#packages[@]} 个包"

# 发布成功后创建 Git 版本 tag（同版本 tag 已存在则跳过，不覆盖已有 tag）
if [ -z "$VERSION" ]; then
    echo "⚠️ 无法从 version.props 读取版本号，跳过创建 Git tag"
exit 0
fi

if ! git -C "$ROOT_DIR" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    echo "⚠️ 当前目录不是 Git 仓库，跳过创建 Git tag"
    exit 0
fi

TAG="v$VERSION"
if git -C "$ROOT_DIR" rev-parse -q --verify "refs/tags/$TAG" >/dev/null; then
    echo "ℹ️ Git tag $TAG 已存在，跳过创建"
else
    if ! git -C "$ROOT_DIR" diff --quiet || ! git -C "$ROOT_DIR" diff --cached --quiet; then
        echo "⚠️ 工作区存在未提交的修改，$TAG 将指向当前 HEAD（$(git -C "$ROOT_DIR" rev-parse --short HEAD)），不包含未提交改动"
    fi
    git -C "$ROOT_DIR" tag -a "$TAG" -m "Release $TAG"
    echo "✅ 已创建 Git tag: $TAG"
fi
