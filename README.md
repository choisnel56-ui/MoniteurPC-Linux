# Moniteur PC pour Linux

> **Page commune Windows + Linux :** [Moniteur PC](https://github.com/choisnel56-ui/MoniteurPC) présente les deux versions côte à côte, avec leurs liens de téléchargement.

Widget de bureau pour Linux qui affiche en direct l'état du PC : température, puissance et utilisation du processeur (cœur par cœur), carte graphique, mémoire vive, disques et réseau. C'est la version Linux de [Moniteur PC](https://github.com/choisnel56-ui/MoniteurPC) pour Windows, avec le même aspect.

Testé sur **Debian 13** (GNOME). Il devrait fonctionner sur les autres distributions récentes en 64 bits (Ubuntu, Linux Mint, Fedora…).

![Moniteur PC pour Linux](docs/screenshots/moniteurpc-linux.png)

*Capture prise dans une machine virtuelle Debian 13 : une machine virtuelle n'a ni capteur de température, ni compteur RAPL, ni vraie carte graphique, d'où les tirets. Sur un vrai PC, ces valeurs s'affichent.*

## Fonctions

- **Processeur** : température, puissance (W), utilisation totale et de chaque cœur, fréquence maximale.
- **Carte graphique NVIDIA** (pilote propriétaire) : température, puissance, utilisation, fréquence, mémoire vidéo, ventilateur. Les valeurs sont lues dans le pilote (`libnvidia-ml.so.1`), comme la version Windows.
- **Carte graphique AMD** (pilote libre `amdgpu`) : température et point chaud, puissance, utilisation, fréquence, mémoire vidéo, ventilateur.
- **Mémoire vive** : utilisation, mémoire disponible, mémoire d'échange (swap).
- **Disques** : espace utilisé de chaque disque monté, débit de lecture et d'écriture.
- **Réseau** : débit de réception et d'envoi.
- **Ventilateurs** de la carte mère, quand le noyau les expose.
- **Consommation totale** du processeur et de la carte graphique.
- Couleurs selon la température : rouge = normal, ambre = chaud, blanc = trop chaud.
- Clic droit sur le widget : premier plan, opacité, démarrage automatique à l'ouverture de session, quitter.
- Largeur réglable : tirez le bord droit du widget avec la souris (le texte garde sa taille). La largeur est retenue.

### Différences avec la version Windows

Certaines fonctions n'existent pas sous Linux, ou s'y font autrement :

- **Compteur d'images par seconde (FPS) en jeu** : non repris (il utilise un mécanisme propre à Windows). Sous Linux, utilisez [MangoHud](https://github.com/flightlessmango/MangoHud), qui affiche FPS, températures et consommation par-dessus les jeux (`sudo apt install mangohud`, puis dans Steam : `mangohud %command%`).
- **Libérer la mémoire** et **Boost jeu** : non repris. Linux gère lui-même son cache mémoire.
- **Réglage du ventilateur de la carte graphique** et détails des barrettes de mémoire (XMP) : non repris.
- **Pilote PawnIO** : inutile, le noyau Linux fournit directement les capteurs.

## Prérequis

- Linux 64 bits (x86-64) avec un bureau graphique (GNOME, KDE Plasma, Xfce…).
- Rien d'autre à installer : le paquet contient sa propre version de .NET.
- **Température du processeur** : pilotes `k10temp` (AMD) ou `coretemp` (Intel), chargés automatiquement sur un PC normal. Dans une machine virtuelle, il n'y a pas de capteur de température.
- **Carte NVIDIA** : le pilote propriétaire NVIDIA (paquet `nvidia-driver`). Avec le pilote libre `nouveau`, la carte n'est pas lue.

### Puissance du processeur (RAPL)

La puissance du processeur vient du compteur d'énergie **RAPL** du noyau (`/sys/class/powercap/intel-rapl:0/energy_uj`, aussi utilisé pour les processeurs AMD récents). Depuis 2020, la plupart des distributions réservent sa lecture à l'administrateur, pour se protéger d'une attaque par canal auxiliaire (« Platypus »). Le widget affiche alors « accès refusé » et un message d'explication.

Pour l'autoriser **pour votre compte seulement**, lancez le script fourni. Une fenêtre demande votre mot de passe :

```bash
pkexec /usr/share/moniteurpc/autoriser-rapl.sh
```

Le script crée un groupe `moniteurpc`, y ajoute votre compte, puis installe une règle qui réserve la lecture du compteur à ce groupe. Les autres comptes de l'ordinateur restent bloqués, ce qui garde la protection contre « Platypus » vis-à-vis d'eux. Fermez ensuite votre session puis rouvrez-la pour que l'autorisation s'applique.

Avec l'archive `.tar.gz`, le script se trouve à la racine de l'archive : `sudo ./autoriser-rapl.sh`.

Pour revenir en arrière, sans redémarrer :

```bash
pkexec /usr/share/moniteurpc/autoriser-rapl.sh --retirer
```

Autre possibilité, ponctuelle : lancer le widget avec `sudo moniteurpc` (déconseillé pour un usage quotidien).

## Installation

### Paquet Debian / Ubuntu (recommandé)

1. Téléchargez `moniteurpc_x.y.z_amd64.deb` dans la page **Releases** du dépôt.
2. Vérifiez si vous le souhaitez son empreinte SHA-256, indiquée dans la release :
   ```bash
   sha256sum moniteurpc_1.1.0_amd64.deb
   ```
3. Installez-le :
   ```bash
   sudo apt install ./moniteurpc_1.1.0_amd64.deb
   ```

« Moniteur PC » apparaît dans le menu des applications. Pour le désinstaller : `sudo apt remove moniteurpc`.

### Archive .tar.gz (toutes distributions)

```bash
sha256sum moniteurpc-1.1.0-linux-x64.tar.gz      # à comparer avec la release
tar xzf moniteurpc-1.1.0-linux-x64.tar.gz
cd moniteurpc-1.1.0-linux-x64
./install.sh            # pour vous seul, sans mot de passe
# ou : sudo ./install.sh  pour tous les utilisateurs
```

Le script copie le programme, ajoute l'entrée « Moniteur PC » au menu des applications et la commande `moniteurpc` (dans `~/.local/bin` : si ce dossier n'existait pas encore, la commande n'est reconnue qu'après la prochaine ouverture de session ; le menu des applications fonctionne tout de suite). Pour le désinstaller : `./uninstall.sh` (ou `sudo ./uninstall.sh`).

## Utilisation

- Le widget se déplace en le faisant glisser. L'épingle le garde au premier plan, le tiret le réduit et la croix le ferme.
- Clic droit : opacité, démarrage automatique à l'ouverture de session, quitter.
- Les réglages (position, opacité…) sont enregistrés dans `~/.config/MoniteurPC/settings.json`.

Options en ligne de commande, pour le diagnostic :

| Commande | Effet |
|---|---|
| `moniteurpc --dump <fichier>` | Liste tous les capteurs détectés dans le fichier, puis quitte. |
| `moniteurpc --capture <fichier.png>` | Enregistre une image du widget après quelques secondes, puis quitte. |
| `moniteurpc --version` | Affiche la version. |

Sur un bureau **Wayland** (GNOME par défaut), le widget passe par XWayland : tout fonctionne, mais certains bureaux ignorent « toujours au premier plan » ou la position enregistrée.

## Compiler depuis les sources

Prérequis : le [SDK .NET 10](https://dotnet.microsoft.com/download) (sous Linux ou Windows) et Python 3 pour les paquets.

```bash
dotnet publish MoniteurPC.csproj -c Release -r linux-x64 --self-contained -o publish/linux-x64 -p:DebugType=none -p:DebugSymbols=false
python3 packaging/build_packages.py publish/linux-x64 1.1.0 dist
```

Le script `packaging/build_packages.py` produit dans `dist/` le paquet `.deb`, l'archive `.tar.gz` et leurs empreintes SHA-256. Il n'a pas besoin de `dpkg-deb` : il fonctionne aussi sous Windows.

Pour lancer directement pendant le développement : `dotnet run`.

## Technologies

- C# / .NET 10
- [Avalonia UI](https://avaloniaui.net/) pour l'interface (équivalent multiplateforme de WPF)
- Capteurs lus directement dans le noyau Linux : `/proc/stat`, `/proc/meminfo`, `/proc/diskstats`, `/proc/net/dev`, `/sys/class/hwmon`, `/sys/class/powercap` (RAPL), `/sys/class/drm` (amdgpu)
- NVML (`libnvidia-ml.so.1`) pour les cartes NVIDIA

## Licence

Distribué sous licence [MIT](LICENSE) : vous pouvez utiliser, copier, modifier et redistribuer ce code librement, à condition de conserver la mention de copyright et le texte de la licence. Le logiciel est fourni « tel quel », sans garantie. Les composants tiers sont listés dans [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
