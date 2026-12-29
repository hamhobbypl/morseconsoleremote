# Install MorseCONSOLE REMOTE with CW Engine RC1

[Polski](README.md) · [Version information](version.txt)

Use this installer on a fresh **Raspberry Pi OS Lite 32-bit Trixie (armhf)** system. A Pi 3B+ or newer is recommended. The installer needs Internet access for dependencies. For an existing RC1 station, use the update package. Bookworm and 64-bit systems require a different build.

**CAT Terminal 2 is enabled by default.** Anyone with the pairing code can send radio commands during receive and transmit, including commands that start transmission or antenna tuning. To disable the terminal, set `"allowRawCat": false` in remote.json. The separate `allowPower` setting does not restrict the terminal. The pairing code travels in plain text. Use a trusted LAN or VPN and keep the ports off the public Internet.

## 1. Prepare the Pi

Set up a user account, networking and SSH in Raspberry Pi Imager. Reserve the Pi’s IP address in DHCP. Copy the archive to the Pi and open a terminal in the folder containing it. Use a clean directory and download the archive from a trusted source.

For the ZIP package, run `unzip RASPBERRYPI_Installer-0.2.zip`. For the tar.gz package, run `tar -xzf MorseCONSOLE-Remote-CW-RC1-armhf.tar.gz`. If you already copied the extracted PUBLIC directory, skip extraction.

```sh
cd PUBLIC
sha256sum -c SHA256SUMS
dpkg --print-architecture
grep VERSION_CODENAME /etc/os-release
```

Stop if any checksum fails or if the system does not report `armhf` and `trixie`.

## 2. Install one hardware configuration

To check dependencies before installing, run `sudo apt-get update` followed by `sh install.sh --check`. The check simulates package installation.

**FT-710 with FT4222**

```sh
sudo sh install.sh --ft4222
```

This downloads LibFT4222 1.4.4.188 from the [usbio archive](https://github.com/strongtek/usbio/tree/main/imports/linux/libft4222-linux-1.4.4.188/build-arm-v7-hf), verifies its SHA-256 checksum and installs a USB access rule. See [FTDI driver information](https://ftdichip.com/software-examples/ft4222h-software-examples/).

**FTDX10 with RP2040 or any station without an RF adapter**

```sh
sudo sh install.sh
```

Both options leave the services stopped until you finish configuration.

## 3. Test the software and identify devices

Run these commands in PUBLIC as your regular user.

```sh
chmod +x morse-engine
python3 test-local.py
hostname -I
arecord -l
ls -l /dev/serial/by-id/
lsusb
```

The local test uses simulated audio and a local port. Expect OK for the CAT 2 default, all three decoders and audio FFT. Missing CAT device messages are expected during this test. Check actual reception and decoding separately.

For FT4222, look for USB ID `0403:601c` and check `ldd /opt/raspremote/lib/libft4222.so` for missing libraries.

## 4. Configure the station

Generate a pairing code and open the configuration file.

```sh
python3 -c 'import secrets,string; print("".join(secrets.choice(string.ascii_uppercase+string.digits) for _ in range(8)))'
sudoedit /etc/raspremote/remote.json
```

* Enter the generated code as a quoted string in `code`. Use exactly eight uppercase ASCII letters or digits.
* Set `bind` to the Pi’s LAN or VPN IPv4 address. The default `127.0.0.1` accepts local connections only. Configure the REMOTE client with the same address, pairing code and TCP port (default 53711).
* Set `cat` to the radio’s CAT port. Prefer a stable path under `/dev/serial/by-id/`. Match `baud` and `stopBits` to the radio (defaults 38400 and 2). For audio only, use a path to a nonexistent port.
* Set `audio` to the ALSA device identified by `arecord -l`, for example `plughw:CARD=CODEC,DEV=0`. Leave `allowPower` false.
* To use the Reverse Beacon Network, run `sudoedit /etc/raspremote/rbn.cfg` and enter your callsign on a single line. An empty file disables RBN.

| Radio | Spectrum settings |
| --- | --- |
| FT-710 (0800) with FT4222 | Set `"rf": true` and `"rfTransport": "auto"`. |
| FTDX10 (0761) with RP2040 | Set rf to true. Auto selects usbCdc. Check rfUsbDevice and rfUsbBaud (defaults /dev/ttyACM0 and 1000000). Firmware MODE_DIAG=0 requires INJECT_MARKER=1. For MODE_DIAG=2 select rawUsb. |
| ID 0840 | Automatic polling reads VFO information only. The audio spectrum uses a synthetic frequency axis when VFO data is available. |
| Missing CAT or unsupported ID | Audio spectrum from 0 to 3 kHz and a 550–850 Hz monitor filter. |

Without an RF adapter, leave rf false. Radios 0800 and 0761 do not automatically switch to audio spectrum when RF hardware is absent. Never use a synthetic axis for tuning.

## 5. Start the server and verify reception

```sh
sudo systemctl enable --now raspremote
systemctl status raspremote --no-pager
sudo journalctl -u raspremote -n 40 --no-pager
```

Select CW or CW-R and keep the radio in receive mode. Check frequency, audio, spectrum and decoded text in REMOTE. The server starts in NEURAL 2.2. Try STANDARD 1.0 and HYBRID 1.0. Once stable, cwEngine should match cwDecoder and the cwDropped and cwRestarts counters should stop increasing. After editing settings, run `sudo systemctl restart raspremote`.

## 6. Optional GPIO keyer

The keyer starts disabled. Run `sudoedit /etc/raspremote/keyer.json`, use the same bind address and leave dryRun true. Run `sudo systemctl enable --now raspremote-keyer` to test without driving the output. The keyer uses UDP 7373 and the pairing code from remote.json. Restart both services after changing the code.

BK-IN checks require a PING response from the keyer. If your station has no keyer, add `"keyerConfig": ""` to remote.json to disable that check. Before enabling physical keying, disconnect the transmitter and verify the interface, GPIO number and polarity. Only then set dryRun to false and restart the keyer service.

The included license files cover third-party components. CW Engine is supplied as a binary.
