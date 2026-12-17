#!/bin/sh
set -eu
[ "$(dpkg --print-architecture)" = armhf ] || {
    echo 'This driver is for Raspberry Pi OS 32-bit (armhf).' >&2
    exit 1
}
cd "$(dirname "$0")/.."
tmp=$(mktemp)
trap 'rm -f "$tmp"' EXIT
curl --fail --location --silent --show-error --retry 2 --max-time 60 \
  https://raw.githubusercontent.com/strongtek/usbio/main/imports/linux/libft4222-linux-1.4.4.188/build-arm-v7-hf/libft4222.so.1.4.4.188 \
  -o "$tmp"
printf '%s  %s\n' 8eba6da3258678761cbc3e493e1084e00fa9daf7788e84df857faab085d3408b "$tmp" | sha256sum -c -
install -m 644 "$tmp" lib/libft4222.so
