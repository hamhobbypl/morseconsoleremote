#!/bin/sh
set -eu
cd "$(dirname "$0")"
mcs -resource:lib/cty.dat,MorseCONSOLE.cty.dat -optimize+ -out:RaspRemote.exe -r:System.Web.Extensions -r:System.Drawing \
  Program.cs PiRadio.cs PiAudio.cs \
  $(find core -name '*.cs' ! -name CwTests.cs -print)
