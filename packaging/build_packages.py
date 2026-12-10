#!/usr/bin/env python3
"""Construit le paquet .deb et l'archive .tar.gz de Moniteur PC à partir de l'application publiée.

Fonctionne sous Linux comme sous Windows (pas besoin de dpkg-deb) : les droits des fichiers
et le propriétaire root sont écrits directement dans les archives.

    python3 packaging/build_packages.py publish/linux-x64 1.0.0 dist
"""
import gzip
import hashlib
import io
import os
import sys
import tarfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
# Date fixe : deux constructions des mêmes fichiers donnent les mêmes archives.
MTIME = int(os.environ.get("SOURCE_DATE_EPOCH", "1767225600"))  # 2026-01-01

DEPENDS = "libc6, libgcc-s1, libstdc++6, zlib1g, libx11-6, libice6, libsm6, libfontconfig1"
DESCRIPTION = """Widget de surveillance du PC (températures, puissance, utilisation)
 Affiche en direct la température, la puissance (RAPL) et l'utilisation de chaque
 cœur du processeur, l'état de la carte graphique NVIDIA (NVML) ou AMD (amdgpu),
 la mémoire vive, les disques et le réseau, ainsi que la consommation totale."""


def is_exec(name):
    return name == "moniteurpc" or name == "createdump" or name.endswith(".so") or name.endswith(".sh")


def read(path):
    with open(path, "rb") as f:
        data = f.read()
    # Scripts et fichiers de configuration : fins de ligne Unix, même depuis une copie Windows.
    if path.endswith((".sh", ".desktop", ".rules", ".md", "LICENSE", ".svg")):
        data = data.replace(b"\r\n", b"\n")
    return data


class Tar:
    """Archive tar.gz avec des entrées « root:root » et des droits explicites."""

    def __init__(self):
        self.buf = io.BytesIO()
        self.gz = gzip.GzipFile(fileobj=self.buf, mode="wb", mtime=MTIME, compresslevel=9)
        self.tar = tarfile.open(fileobj=self.gz, mode="w", format=tarfile.GNU_FORMAT)
        self.dirs = set()

    def _info(self, name, kind, mode):
        ti = tarfile.TarInfo(name)
        ti.type, ti.mode, ti.mtime = kind, mode, MTIME
        ti.uid = ti.gid = 0
        ti.uname = ti.gname = "root"
        return ti

    def dir(self, name):
        name = name.rstrip("/")
        if not name or name in (".",) or name in self.dirs:
            return
        self.dir(os.path.dirname(name))
        self.dirs.add(name)
        self.tar.addfile(self._info(name + "/", tarfile.DIRTYPE, 0o755))

    def file(self, name, data, mode=0o644):
        self.dir(os.path.dirname(name))
        ti = self._info(name, tarfile.REGTYPE, mode)
        ti.size = len(data)
        self.tar.addfile(ti, io.BytesIO(data))

    def link(self, name, target):
        self.dir(os.path.dirname(name))
        ti = self._info(name, tarfile.SYMTYPE, 0o777)
        ti.linkname = target
        self.tar.addfile(ti)

    def close(self):
        self.tar.close()
        self.gz.close()
        return self.buf.getvalue()


def app_files(publish):
    for dirpath, _, files in os.walk(publish):
        for f in sorted(files):
            full = os.path.join(dirpath, f)
            rel = os.path.relpath(full, publish).replace(os.sep, "/")
            yield rel, read(full), 0o755 if is_exec(f) else 0o644


def ar_member(name, data):
    header = f"{name:<16}{MTIME:<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}`\n".encode()
    assert len(header) == 60
    return header + data + (b"\n" if len(data) % 2 else b"")


def build_deb(publish, version, out):
    data = Tar()
    md5 = []
    size = 0

    def add(path, content, mode=0o644):
        nonlocal size
        data.file("./" + path, content, mode)
        md5.append(f"{hashlib.md5(content).hexdigest()}  {path}\n")
        size += len(content)

    for rel, content, mode in app_files(publish):
        add("opt/moniteurpc/" + rel, content, mode)
    data.link("./usr/bin/moniteurpc", "/opt/moniteurpc/moniteurpc")
    add("usr/share/applications/moniteurpc.desktop", read(os.path.join(HERE, "moniteurpc.desktop")))
    add("usr/share/icons/hicolor/256x256/apps/moniteurpc.png", read(os.path.join(ROOT, "Assets", "moniteurpc.png")))
    add("usr/share/icons/hicolor/scalable/apps/moniteurpc.svg", read(os.path.join(ROOT, "Assets", "moniteurpc.svg")))
    add("usr/share/moniteurpc/60-moniteurpc-rapl.rules", read(os.path.join(HERE, "60-moniteurpc-rapl.rules")))
    add("usr/share/moniteurpc/autoriser-rapl.sh", read(os.path.join(HERE, "autoriser-rapl.sh")), 0o755)
    copyright_text = (
        b"Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/\n"
        b"Upstream-Name: MoniteurPC-Linux\nSource: https://github.com/choisnel56-ui/MoniteurPC-Linux\n\n"
        b"Files: *\nCopyright: 2026 choisnel56-ui\nLicense: MIT\n\n"
        + b"\n".join(b" " + (l if l.strip() else b".") for l in read(os.path.join(ROOT, "LICENSE")).splitlines())
        + b"\n\nComment: composants tiers (Avalonia, SkiaSharp, HarfBuzzSharp, police Inter, .NET)\n"
        b" voir /usr/share/doc/moniteurpc/THIRD-PARTY-NOTICES.md\n"
    )
    add("usr/share/doc/moniteurpc/copyright", copyright_text)
    add("usr/share/doc/moniteurpc/THIRD-PARTY-NOTICES.md", read(os.path.join(ROOT, "THIRD-PARTY-NOTICES.md")))

    control = (
        f"Package: moniteurpc\nVersion: {version}\nArchitecture: amd64\n"
        f"Maintainer: choisnel56-ui <366174169+choisnel56-ui@users.noreply.github.com>\n"
        f"Installed-Size: {size // 1024}\nDepends: {DEPENDS}\nSection: utils\nPriority: optional\n"
        f"Homepage: https://github.com/choisnel56-ui/MoniteurPC-Linux\nDescription: {DESCRIPTION}\n"
    ).encode()
    refresh = (
        b"#!/bin/sh\nset -e\n"
        b"command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q /usr/share/applications || true\n"
        b"command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t /usr/share/icons/hicolor || true\n"
    )
    ctl = Tar()
    ctl.file("./control", control)
    ctl.file("./md5sums", "".join(md5).encode())
    ctl.file("./postinst", refresh, 0o755)
    ctl.file("./postrm", refresh, 0o755)

    deb = b"!<arch>\n" + ar_member("debian-binary", b"2.0\n") \
        + ar_member("control.tar.gz", ctl.close()) + ar_member("data.tar.gz", data.close())
    path = os.path.join(out, f"moniteurpc_{version}_amd64.deb")
    with open(path, "wb") as f:
        f.write(deb)
    return path


def build_targz(publish, version, out):
    top = f"moniteurpc-{version}-linux-x64"
    t = Tar()
    for rel, content, mode in app_files(publish):
        t.file(f"{top}/app/{rel}", content, mode)
    t.file(f"{top}/install.sh", read(os.path.join(HERE, "install.sh")), 0o755)
    t.file(f"{top}/uninstall.sh", read(os.path.join(HERE, "uninstall.sh")), 0o755)
    t.file(f"{top}/moniteurpc.desktop", read(os.path.join(HERE, "moniteurpc.desktop")))
    t.file(f"{top}/60-moniteurpc-rapl.rules", read(os.path.join(HERE, "60-moniteurpc-rapl.rules")))
    t.file(f"{top}/autoriser-rapl.sh", read(os.path.join(HERE, "autoriser-rapl.sh")), 0o755)
    t.file(f"{top}/moniteurpc.png", read(os.path.join(ROOT, "Assets", "moniteurpc.png")))
    t.file(f"{top}/moniteurpc.svg", read(os.path.join(ROOT, "Assets", "moniteurpc.svg")))
    for doc in ("README.md", "LICENSE", "THIRD-PARTY-NOTICES.md"):
        t.file(f"{top}/{doc}", read(os.path.join(ROOT, doc)))
    path = os.path.join(out, f"{top}.tar.gz")
    with open(path, "wb") as f:
        f.write(t.close())
    return path


def main():
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    publish, version, out = sys.argv[1:]
    if not os.path.isfile(os.path.join(publish, "moniteurpc")):
        sys.exit(f"Application publiée introuvable dans {publish}")
    os.makedirs(out, exist_ok=True)
    for path in (build_deb(publish, version, out), build_targz(publish, version, out)):
        digest = hashlib.sha256(read(path)).hexdigest()
        with open(path + ".sha256", "w", newline="\n") as f:
            f.write(f"{digest}  {os.path.basename(path)}\n")
        print(f"{digest}  {path}  ({os.path.getsize(path) / 1e6:.1f} Mo)")


if __name__ == "__main__":
    main()
