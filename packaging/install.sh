#!/bin/sh
# Installe Moniteur PC à partir de l'archive .tar.gz.
#   ./install.sh          installation pour l'utilisateur courant (sans mot de passe)
#   sudo ./install.sh     installation pour tous les utilisateurs
set -eu

here=$(cd "$(dirname "$0")" && pwd)

if [ "$(id -u)" -eq 0 ]; then
    dest=/opt/moniteurpc
    bin=/usr/local/bin
    apps=/usr/share/applications
    icons=/usr/share/icons/hicolor
else
    data=${XDG_DATA_HOME:-$HOME/.local/share}
    dest=$data/moniteurpc
    bin=$HOME/.local/bin
    apps=$data/applications
    icons=$data/icons/hicolor
fi

echo "Installation dans $dest"
rm -rf "$dest"
mkdir -p "$dest" "$bin" "$apps" "$icons/256x256/apps" "$icons/scalable/apps"
cp -R "$here/app/." "$dest/"
chmod 755 "$dest/moniteurpc"
ln -sf "$dest/moniteurpc" "$bin/moniteurpc"

cp "$here/moniteurpc.png" "$icons/256x256/apps/moniteurpc.png"
cp "$here/moniteurpc.svg" "$icons/scalable/apps/moniteurpc.svg"
# Chemin complet : ~/.local/bin n'est pas toujours dans le PATH du menu des applications.
sed "s|^Exec=.*|Exec=$dest/moniteurpc|" "$here/moniteurpc.desktop" > "$apps/moniteurpc.desktop"

command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$apps" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$icons" || true

echo "Terminé. « Moniteur PC » est dans le menu des applications."
case ":$PATH:" in
    *":$bin:"*) echo "Commande : moniteurpc" ;;
    *) echo "Commande : $bin/moniteurpc (ou simplement « moniteurpc » après la prochaine ouverture de session)" ;;
esac
