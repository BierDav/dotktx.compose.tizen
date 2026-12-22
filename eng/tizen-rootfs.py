#!/usr/bin/env python3
"""Builds an ARMv7 soft-float root file system from the public Tizen release packages.

    tizen-rootfs.py <version> <directory> <package>...

Resolves the packages' dependencies in the release's own metadata, checks each download against the SHA-256
in it and unpacks it with bsdtar or rpm2cpio. Used to cross-build against the glibc a TV has, and to run the result
under qemu with that Tizen version's own libc and .NET runtime. The packages are only unpacked: their install
scripts never run.
"""
import concurrent.futures, gzip, hashlib, os, re, shutil, subprocess, sys, urllib.request
import xml.etree.ElementTree as ET

COMMON = "{http://linux.duke.edu/metadata/common}"
RPM = "{http://linux.duke.edu/metadata/rpm}"
# Needed at install time only, or by services that never run here.
SKIP = {"bash", "coreutils", "filesystem", "systemd", "dbus", "pkg-config", "aul", "glibc-locale"}


def fetch(url):
    for attempt in range(4):
        try:
            with urllib.request.urlopen(url, timeout=60) as r:
                return r.read()
        except OSError:
            if attempt == 3:
                raise


def main():
    version, root, *wanted = sys.argv[1:]
    packages, provides = {}, {}
    for part in ("Base", "Unified"):
        repo = f"http://download.tizen.org/releases/milestone/TIZEN/Tizen-{version}/Tizen-{version}-{part}/latest/repos/standard/packages/"
        primary = re.search(r'repodata/[^"]*primary\.xml\.gz', fetch(repo + "repodata/repomd.xml").decode()).group()
        for p in ET.fromstring(gzip.decompress(fetch(repo + primary))):
            if p.findtext(COMMON + "arch") not in ("armv7l", "noarch"):
                continue
            name, f = p.findtext(COMMON + "name"), p.find(COMMON + "format")
            packages[name] = (repo + p.find(COMMON + "location").get("href"), p.findtext(COMMON + "checksum"),
                              [e.get("name") for e in f.iterfind(f"{RPM}requires/{RPM}entry")])
            for e in f.iterfind(f"{RPM}provides/{RPM}entry"):
                provides.setdefault(e.get("name"), name)
    todo, chosen = list(wanted), {}
    while todo:
        name = todo.pop()
        if name in chosen or name in SKIP:
            continue
        if name not in packages:
            sys.exit(f"no package {name} in Tizen {version}")
        chosen[name] = packages[name]
        todo += [provides[r] for r in packages[name][2] if r in provides]
    os.makedirs(root, exist_ok=True)

    def download(item):
        name, (url, digest, _) = item
        data = fetch(url)
        if hashlib.sha256(data).hexdigest() != digest:
            sys.exit(f"checksum mismatch: {url}")
        return name, url, data

    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        for name, url, data in pool.map(download, sorted(chosen.items())):
            print(os.path.basename(url))
            if shutil.which("bsdtar"):
                subprocess.run(["bsdtar", "-xf", "-", "-C", root], input=data, check=True)
                continue
            cpio = subprocess.run(["rpm2cpio", "-"], input=data, stdout=subprocess.PIPE, check=True).stdout
            subprocess.run(["cpio", "-idmu", "--quiet", "--no-absolute-filenames"], input=cpio, cwd=root, check=True)
    # Linker scripts name absolute paths, which would escape the sysroot for some linkers.
    for lib in ("libc.so", "libpthread.so", "libm.so"):
        path = os.path.join(root, "usr/lib", lib)
        if os.path.isfile(path) and not os.path.islink(path) and open(path, "rb").read(2) == b"/*":
            text = open(path).read()
            open(path, "w").write(re.sub(r"(?:/usr)?/lib/(\S+)", r"\1", text))
    asm = os.path.join(root, "usr/include/asm")
    if not os.path.lexists(asm) and os.path.isdir(os.path.join(root, "usr/include/asm-arm")):
        os.symlink("asm-arm", asm)


main()
