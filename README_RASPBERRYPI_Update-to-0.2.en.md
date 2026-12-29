# Update MorseCONSOLE REMOTE to CAT Terminal 2

[Polski](README.md) · [Version information](version.txt)

Use this package for a running PUBLIC RC1 installation without Big CTY, CAT trial 1 or CAT trial 2 in `/opt/raspremote`. No OS reinstall or dependency downloads are needed. Do not run install.sh.

**CAT Terminal 2 is enabled by default.** Anyone with the pairing code can send commands during receive and transmit, including commands that start transmission or antenna tuning. Use a trusted LAN or VPN. Keep the ports off the public Internet. To disable the terminal, set `"allowRawCat": false` in `/etc/raspremote/remote.json`. If omitted, this setting defaults to true. An existing false value is preserved.

## 1. Prepare the station

Copy the archive to a clean directory on the Pi. Run `unzip RASPBERRYPI_Update-to-0.2.zip` or `tar -xzf MorseCONSOLE-Remote-CAT2-Update-armhf.tar.gz`, depending on the package. Skip extraction if you already have the UPDATE directory.

Stop transmitting and keying. Leave the radio in receive mode and disconnect REMOTE clients. Keep the server running so CAT can confirm the radio is receiving.

## 2. Check compatibility

```sh
cd UPDATE
sha256sum -c SHA256SUMS
sudo python3 -I update.py --check
```

This checks compatibility without restarting the server. Stop if a checksum or compatibility check fails. Check the reported allowRawCat value before continuing.

## 3. Apply and verify

```sh
sudo python3 -I update.py
cat /opt/raspremote/version.txt
```

Save the path printed next to Backup. The updater backs up and replaces RaspRemote.exe and version.txt, restarts raspremote and restores your CW decoder selection. It leaves station settings, the GPIO keyer and CW Engine unchanged. Keep power connected. If verification fails, the updater attempts to restore the previous version.

After success, look for CAT Terminal 2 in version.txt. Reconnect REMOTE and check reception.

## 4. Manual rollback

Keep the radio in receive mode and the keyer idle. Replace the example path below with the exact backup path printed during the update.

```sh
backup=/var/backups/raspremote-pre-cat2-XXXXXXXX
sudo test -f "$backup/RaspRemote.exe" && sudo test -f "$backup/version.txt" &&
sudo systemctl stop raspremote &&
sudo install -m 644 "$backup/RaspRemote.exe" "$backup/version.txt" /opt/raspremote/ &&
sudo systemctl start raspremote
```
