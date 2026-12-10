#!/bin/sh
# Désinstalle Moniteur PC installé avec install.sh (même utilisateur, ou sudo pour l'installation système).
set -eu

if [ "$(id -u)" -eq 0 ]; then
    dest=/opt/moniteurpc; bin=/usr/local/bin; apps=/usr/share/applications; icons=/usr/share/icons/hicolor
else
    data=${XDG_DATA_HOME:-$HOME/.local/share}
    dest=$data/moniteurpc; bin=$HOME/.local/bin; apps=$data/applications; icons=$data/icons/hicolor
fi

rm -rf "$dest"
rm -f "$bin/moniteurpc" "$apps/moniteurpc.desktop" \
      "$icons/256x256/apps/moniteurpc.png" "$icons/scalable/apps/moniteurpc.svg"
rm -f "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/moniteurpc.desktop"
echo "Moniteur PC est désinstallé. Les réglages restent dans ~/.config/MoniteurPC (à supprimer si vous le souhaitez)."
