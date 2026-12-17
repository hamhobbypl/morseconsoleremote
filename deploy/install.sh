#!/bin/sh
set -eu
[ "$(id -u)" -eq 0 ] || { echo 'Run with sudo.' >&2; exit 1; }
cd "$(dirname "$0")/.."
[ -f RaspRemote.exe ] || { echo 'Run sh build.sh first.' >&2; exit 1; }
if ! id raspremote >/dev/null 2>&1; then
    useradd --system --user-group --no-create-home --shell /usr/sbin/nologin raspremote
fi
install -d /opt/raspremote/lib /opt/raspremote/keyer /etc/raspremote
install -m 644 RaspRemote.exe run.sh /opt/raspremote/
install -m 644 keyer/server.py keyer/cw.py /opt/raspremote/keyer/
if [ -f lib/libft4222.so ]; then
    install -m 644 lib/libft4222.so /opt/raspremote/lib/
fi
install -m 644 deploy/raspremote.service deploy/raspremote-keyer.service /etc/systemd/system/
install -D -m 644 deploy/ft4222.conf /etc/systemd/system/raspremote.service.d/ft4222.conf
install -m 644 deploy/60-raspremote-ft4222.rules /etc/udev/rules.d/
for pair in 'remote.example.json remote.json' 'keyer/keyer.example.json keyer.json'; do
    set -- $pair
    if [ ! -e "/etc/raspremote/$2" ]; then
        install -o root -g raspremote -m 640 "$1" "/etc/raspremote/$2"
    fi
done
if [ ! -e /etc/raspremote/rbn.cfg ]; then
    install -o root -g raspremote -m 640 /dev/null /etc/raspremote/rbn.cfg
fi
udevadm control --reload-rules
udevadm trigger --action=add --subsystem-match=usb --attr-match=idVendor=0403 --attr-match=idProduct=601c
systemctl daemon-reload
