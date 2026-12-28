#!/bin/bash
# Linuxでの画面テスト。インストール済みの watchapp を、仮想の画面の中でマウスで操作する。 tests/linux.sh <画像の保存先>
# 必要なもの: xvfb openbox picom xdotool imagemagick x11-utils
shots=$(realpath -m "${1:-shots}"); mkdir -p "$shots"
work=$(mktemp -d); export HOME=$work/home; mkdir -p "$HOME" "$work/bin"; unset XDG_DATA_HOME XDG_CONFIG_HOME
data=$HOME/.local/share/WatchApp; config=$data/config.xml
export DISPLAY=:77 LANG=C.UTF-8 TZ=Asia/Tokyo PATH=$work/bin:$PATH
for c in paplay notify-send; do printf '#!/bin/sh\necho "$@" >> %s/%s.log\nsleep 1\n' "$work" $c > "$work/bin/$c"; chmod +x "$work/bin/$c"; done
bad=0
is() { if [ "$1" = "$2" ]; then echo "ok   $3"; else echo "FAIL $3  got=$1 want=$2"; bad=$((bad+1)); fi; }
yes() { if eval "$1"; then echo "ok   $2"; else echo "FAIL $2"; bad=$((bad+1)); fi; }
shot() { import -window root "$shots/linux-$1.png"; }
dot() { import -window root -crop "1x1+$1+$2" -depth 8 txt:- | grep -o '#[0-9A-Fa-f]\{6\}' | head -1; }
click() { xdotool mousemove $1 $2; sleep .5; xdotool click ${3:-1}; sleep ${4:-1}; }
get() { sed -n "s|.*<$1>\(.*\)</$1>.*|\1|p" "$config" | head -1; }
start() { watchapp "$@" >> "$work/app.log" 2>&1 & sleep 5; }
count() { pgrep -fc 'mono .*WatchApp\.exe'; }

Xvfb :77 -screen 0 1280x800x24 >/dev/null 2>&1 & xvfb=$!
sleep 1; openbox >/dev/null 2>&1 &
[ -n "$NO_COMPOSITOR" ] || picom --backend xrender >/dev/null 2>&1 &
sleep 1
xmessage -geometry 700x700+500+0 -bg '#336699' background >/dev/null 2>&1 & # 時計の後ろに置く画面
sleep 1

start
is $(count) 1 起動
shot clock
back=$(dot 1020 28)
is "$back" "#336699" "時計の角は後ろが透けて見える"
yes '[ "$(dot 1090 60)" != "#336699" ]' 時計が画面に出ている
click 1020 28 1 .5
is "$(xprop -root _NET_ACTIVE_WINDOW | grep -c 0x)" 1 "透けた所のクリックは後ろの画面に届く"

xdotool mousemove 1126 130; sleep 1; shot buttons
yes '[ "$(dot 1016 265)" != "#336699" ]' カーソルを乗せるとボタンが出る
xdotool mousemove 300 600; sleep 1
is "$(dot 1016 265)" "#336699" カーソルを外すとボタンが消える

xdotool mousemove 1126 90 mousedown 1; for i in 1 2 3 4 5; do xdotool mousemove $((1126 - i * 60)) $((90 + i * 40)); sleep .1; done; xdotool mouseup 1; sleep 1
is "$(get X),$(get Y)" "716,224" マウスで動かす
xdotool mousemove 826 330 keydown ctrl; for i in 1 2 3 4 5; do xdotool click 4; sleep .1; done; xdotool keyup ctrl; sleep 1; xdotool mousemove 300 600; sleep 1
is "$(get Size)" 280 "Ctrlとホイールで大きくする"
is "$(get X),$(get Y)" "656,224" 大きくしても右上の角は動かない
xdotool mousemove 860 330 click 1 click 1; sleep 1
is "$(get Analog)" false ダブルクリックでデジタルに替わる
xdotool mousemove 860 330 click 1 click 1; sleep 1
is "$(get Analog)" true もう一度で戻る

click 860 330 3; shot menu
is "$(dot 1150 452)" "#FFFFFF" 右クリックのメニュー
click 900 510 1 1.5; shot submenu
is "$(dot 1150 452)" "#FFFFFF" 下の階層を開いてもメニューは残る
click 520 60 1 1
is "$(dot 1150 452)" "#336699" ほかの画面を押すとメニューが閉じる
click 860 330 3; click 100 700
is "$(dot 1150 452)" "#336699" 何もない所を押すとメニューが閉じる
click 860 330 3; xdotool key Escape; sleep 1
is "$(dot 1150 452)" "#336699" Escキーでメニューが閉じる
shot menu-closed

# 1秒のタイマーと、1分以内に鳴るアラームを設定ファイルに入れて起動し直す
pkill -f 'mono .*WatchApp\.exe'; sleep 1
at=$(date -d '+12 seconds' +%Y-%m-%dT%H:%M:%S)
sed -i "s|<Alarms />|<Alarms><AlarmItem><Hour>7</Hour><Minute>0</Minute><Label>テスト</Label><Enabled>true</Enabled><Days>0</Days><At>$at</At><Sound>4</Sound></AlarmItem></Alarms>|; s|<X>.*</X>|<X>1016</X>|; s|<Y>.*</Y>|<Y>24</Y>|; s|<Size>.*</Size>|<Size>220</Size>|; s|<Analog>true|<Analog>false|; s|<DigitalFace>0|<DigitalFace>4|" "$config"
start; sleep 10; shot alarm
yes "grep -q sound.wav $work/paplay.log" アラームの音を鳴らす
yes '[ $(grep -c sound.wav '"$work"'/paplay.log) -ge 2 ]' 止めるまでくり返す
click 664 368; a=$(wc -l < "$work/paplay.log"); sleep 3
is "$(wc -l < "$work/paplay.log")" "$a" 「止める」で音が止まる
shot alarm-stopped

watchapp >> "$work/app.log" 2>&1; sleep 1
is $(count) 1 二重に起動しない
click 700 600
yes '[ "$(dot 1090 60)" != "#336699" ]' ほかの画面を押しても時計は手前に残る
click 1100 60 3; shot menu2; bottom=$(import -window root -crop 1x600+1000+66 -depth 8 txt:- | grep -i "#FFFFFF" | tail -1 | sed "s/^0,\([0-9]*\):.*/\1/"); click 910 $((66 + bottom - 37)) 1 1.5; shot hidden   # 「隠す」
is "$(dot 1090 60)" "#336699" メニューの「隠す」で隠れる
watchapp >> "$work/app.log" 2>&1; sleep 1.5
yes '[ "$(dot 1090 60)" != "#336699" ]' もう一度起動すると出てくる
click 700 600
yes '[ "$(dot 1090 60)" != "#336699" ]' 出し直したあとも手前に残る
xdotool mousemove 1100 60; sleep 1; shot digital

# 更新: 版だけを上げたパッケージを入れると、利用者のフォルダーに入り、新しいほうが起動する
if [ -n "$DEB" ]; then
  mkdir "$work/new"; dpkg-deb -R "$DEB" "$work/new"; echo 99.0.0 > "$work/new/usr/lib/watchapp/version"
  dpkg-deb -b "$work/new" "$work/new.deb" >/dev/null
  old=$(pgrep -f 'mono .*WatchApp\.exe')
  mono "$(dirname "$DEB")/../bin/linux/Tests.exe" install "$work/new.deb" "$data" > "$work/install.log" 2>&1; grep -E 'ok|FAIL' "$work/install.log"
  sleep 1; kill $old; sleep 6
  yes "pgrep -f 'mono $data/app/WatchApp.exe' >/dev/null" 更新した版に入れ替わる
  is $(count) 1 更新後も1つだけ動く
  yes "[ -f $config ]" 設定が残る
fi
shot last
pkill -f 'mono .*WatchApp\.exe'
grep -v 'Gtk not found\|locale modifiers' "$work/app.log"
grep -q 'Exception' "$work/app.log" && { echo "FAIL 例外"; bad=$((bad+1)); }
kill $xvfb
[ $bad = 0 ] && echo "ALL OK" || { echo "$bad FAILED"; exit 1; }
