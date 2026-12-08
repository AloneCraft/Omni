"""Receipt checks shared by the Python acceptance and release verdict runners."""
import hashlib
import json
from pathlib import Path
import subprocess
import tarfile

REPO = Path(__file__).resolve().parents[2]
SOURCE_PATHS = ("Assets/Omni/Core", "Assets/Omni/Samples/QuickStart",
                "Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs",
                "Packaging/packages.json")
ATTESTATION = ".attestation.p7m"


def sha(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def read_package_json(tar):
    member = tar.getmember("package/package.json")
    if not member.isfile():
        raise ValueError("Archive package.json is not a regular file")
    return json.loads(tar.extractfile(member).read().decode("utf-8-sig"))


def package_json(archive):
    with tarfile.open(archive, "r:gz") as tar:
        return read_package_json(tar)


def attestation_problem(tar):
    members = [member for member in tar.getmembers() if member.name.rsplit("/", 1)[-1] == ATTESTATION]
    if len(members) != 1:
        return f"Archive must contain exactly one {ATTESTATION} (found {len(members)})"
    member = members[0]
    if member.name.removeprefix("./") not in (ATTESTATION, f"package/{ATTESTATION}"):
        return f"Archive {ATTESTATION} is outside the package root"
    if not member.isfile() or member.size == 0:
        return f"Archive {ATTESTATION} must be a nonempty regular file"
    return None


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), *args], encoding="utf-8").strip()


def make(archive, manifest, repo=REPO):
    archive, manifest = Path(archive).resolve(), Path(manifest).resolve()
    exported = json.loads(manifest.read_text(encoding="utf-8-sig"))
    digest = sha(archive)
    if exported.get("packageSha256") != digest:
        raise ValueError("Export manifest does not describe this archive")
    with tarfile.open(archive, "r:gz") as tar:
        package = read_package_json(tar)
        if exported.get("signed") is True and (problem := attestation_problem(tar)):
            raise ValueError(problem)
    dirty = [line for line in git(repo, "status", "--porcelain", "--", *SOURCE_PATHS).splitlines() if line]
    return {
        "receiptVersion": 1,
        "archive": archive.name, "packageSha256": digest, "bytes": archive.stat().st_size,
        "version": package.get("version"), "packageRevision": (package.get("repository") or {}).get("revision"),
        "signed": exported.get("signed") is True, "signingOrganizationId": exported.get("signingOrganizationId"),
        "unsignedPackageSha256": exported.get("unsignedPackageSha256"),
        "unityVersion": exported.get("unityVersion"),
        "commit": git(repo, "rev-parse", "HEAD"),
        "sourcePaths": list(SOURCE_PATHS), "sourceClean": not dirty, "dirtySources": dirty[:50],
        "manifestSha256": sha(manifest),
    }


def verify(receipt, archive, release=False):
    """Return a list of problems; empty means the archive is the receipted one (and releasable if asked)."""
    problems = []
    if sha(archive) != receipt.get("packageSha256"):
        problems.append("Archive SHA-256 differs from the receipt")
    if not release:
        return problems
    if receipt.get("signed") is not True:
        problems.append("Archive is not signed")
    if receipt.get("sourceClean") is not True:
        problems.append("Core sources had uncommitted changes at export")
    recorded_revision = receipt.get("packageRevision")
    if not recorded_revision or recorded_revision != receipt.get("commit"):
        problems.append("package.json revision does not match the recorded commit")
    try:
        with tarfile.open(archive, "r:gz") as tar:
            package = read_package_json(tar)
            if problem := attestation_problem(tar):
                problems.append(problem)
    except (OSError, tarfile.TarError, ValueError, KeyError) as error:
        problems.append(f"Cannot read archive package.json: {error}")
    else:
        repository = package.get("repository") if isinstance(package, dict) else None
        embedded_revision = repository.get("revision") if isinstance(repository, dict) else None
        if not isinstance(embedded_revision, str) or not embedded_revision or embedded_revision != recorded_revision:
            problems.append("Archive package.json revision does not match the receipt")
    return problems
