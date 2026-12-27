#!/usr/bin/env bash
# clean-worktrees.test.sh [folder]: runs clean-worktrees.ps1 -Go on a small repository of its own, one tree of each kind, and says what is wrong.
# Run it after any change to that script. The folder must not be there yet; it is made and removed.
set -euo pipefail
script=$(cd "$(dirname "$0")" && pwd)/clean-worktrees.ps1
R=${1:-F:/clean-worktrees-test}
[[ -e $R ]] && { echo "$R is there already" >&2; exit 1; }

commit() { git add -A; git -c user.name=test -c user.email=test@example.com commit -q -m "$1"; }
win() { echo "${1//\//\\}"; }
old() {
    local admin
    find "$1" -exec touch -h -d '10 days ago' {} +
    admin=$(git -C "$1" rev-parse --absolute-git-dir)
    touch -d '10 days ago' "$admin/HEAD" "$admin/index" "$admin/logs/HEAD"
}
tree() {
    git worktree add -q -b "$1" "$R/$1"
    mkdir -p "$R/$1/managed/P/bin/Debug" "$R/$1/managed/P/obj"
    echo x > "$R/$1/managed/P/bin/Debug/a.dll"
    echo x > "$R/$1/managed/P/obj/a"
}

mkdir -p "$R/main/build" "$R/main/managed/P" "$R/main/tools/corpus" "$R/demos"
cd "$R/main"
git init -q -b main
echo demo > "$R/demos/a.dem"
echo '<Project/>' > managed/P/P.csproj
echo keep > tools/corpus/keep
printf 'bin/\nobj/\nTestResults/\ntools/corpus/local/\n' > .gitignore
cp "$script" build/
commit first

tree finished; old "$R/finished"; cmd //c "mklink /J $(win "$R/finished/tools/corpus/local") $(win "$R/demos")" > /dev/null
tree owndemos; mkdir "$R/owndemos/tools/corpus/local"; echo only > "$R/owndemos/tools/corpus/local/b.dem"; old "$R/owndemos"
tree dirty; echo new > "$R/dirty/managed/P/deep.cs"; old "$R/dirty"
tree fresh; old "$R/fresh"; echo y > "$R/fresh/managed/P/bin/Debug/a.dll"
tree yesterday; old "$R/yesterday"; touch -d '30 hours ago' "$R/yesterday/managed/P/bin/Debug/a.dll"
tree inuse; old "$R/inuse"
tree unmerged; (cd "$R/unmerged"; echo z > z; commit second); old "$R/unmerged"
tree locked; git worktree lock "$R/locked"; old "$R/locked"

exec 9< "$R/inuse/managed/P/bin/Debug/a.dll"
pwsh -NoProfile -File build/clean-worktrees.ps1 -Go
exec 9<&-

# Again, but for the one in use: a tree built 30 hours ago lost its output just now, and is not three days still for that.
git worktree lock "$R/inuse"
pwsh -NoProfile -File build/clean-worktrees.ps1 -Go

wrong=0
expect() { [[ -e $R/$2 ]] && is=there || is=gone; [[ $is == "$1" ]] || { echo "WRONG: $2 is $is" >&2; wrong=1; }; }
expect gone finished
expect there demos/a.dem
expect there owndemos/tools/corpus/local/b.dem
expect there dirty/managed/P/deep.cs
expect there unmerged/z
expect there yesterday/managed/P/P.csproj
for name in dirty owndemos unmerged yesterday; do expect gone "$name/managed/P/bin"; done
for name in fresh inuse locked; do expect there "$name/managed/P/bin/Debug/a.dll"; done

cd /
cmd //c "rmdir /s /q $(win "$R")"
[[ $wrong -eq 0 ]] && echo "clean-worktrees: every kind of tree got what it should"
exit $wrong
