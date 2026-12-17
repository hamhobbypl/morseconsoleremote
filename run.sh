#!/bin/sh
set -eu
cd "$(dirname "$0")"
export MONO_PATH="$PWD/lib${MONO_PATH:+:$MONO_PATH}"
exec mono RaspRemote.exe "${1:-remote.json}"
