#!/bin/sh
# Moniteur PC : autorise votre compte (et lui seul) à lire la puissance du processeur (RAPL),
# sans lancer le widget en administrateur.
#
#   pkexec /usr/share/moniteurpc/autoriser-rapl.sh           autoriser le compte qui lance la commande
#   sudo ./autoriser-rapl.sh [compte]                         idem, ou pour le compte indiqué
#   pkexec /usr/share/moniteurpc/autoriser-rapl.sh --retirer  revenir en arrière
set -e

RULE=/etc/udev/rules.d/60-moniteurpc-rapl.rules
GROUP=moniteurpc
HERE=$(dirname "$(readlink -f "$0")")

if [ "$(id -u)" -ne 0 ]; then
    echo "Ce script doit être lancé avec pkexec ou sudo." >&2
    exit 1
fi

# Compte concerné : celui qui a lancé pkexec ou sudo, sinon celui donné en argument.
USER_NAME=""
if [ -n "$PKEXEC_UID" ]; then
    USER_NAME=$(getent passwd "$PKEXEC_UID" | cut -d: -f1)
elif [ -n "$SUDO_USER" ]; then
    USER_NAME=$SUDO_USER
fi

zones() {
    for f in /sys/class/powercap/intel-rapl*/energy_uj /sys/class/powercap/intel-rapl*/*/energy_uj; do
        [ -e "$f" ] && echo "$f"
    done
}

if [ "$1" = "--retirer" ]; then
    rm -f "$RULE"
    udevadm control --reload
    for f in $(zones); do chgrp root "$f"; chmod 0400 "$f"; done   # tout de suite, sans redémarrer
    if getent group "$GROUP" >/dev/null; then groupdel "$GROUP"; fi
    echo "Autorisation retirée : la puissance du processeur est de nouveau réservée à l'administrateur."
    exit 0
fi

[ -n "$1" ] && USER_NAME=$1
if [ -z "$USER_NAME" ] || [ "$USER_NAME" = root ] || ! getent passwd "$USER_NAME" >/dev/null; then
    echo "Compte à autoriser introuvable. Indiquez-le : sudo $0 nom_du_compte" >&2
    exit 1
fi

getent group "$GROUP" >/dev/null || groupadd --system "$GROUP"
usermod -a -G "$GROUP" "$USER_NAME"

if [ -f "$HERE/60-moniteurpc-rapl.rules" ]; then
    install -m 0644 "$HERE/60-moniteurpc-rapl.rules" "$RULE"
else
    install -m 0644 /usr/share/moniteurpc/60-moniteurpc-rapl.rules "$RULE"
fi
udevadm control --reload
udevadm trigger --action=add --subsystem-match=powercap
udevadm settle

echo "Le compte « $USER_NAME » peut lire la puissance du processeur (groupe $GROUP)."
echo "Fermez votre session puis rouvrez-la pour que l'autorisation s'applique au widget."
