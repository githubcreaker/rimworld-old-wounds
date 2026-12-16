#!/usr/bin/env python3
"""Checks the XML of a RimWorld mod's repository, without the game. XML.md here says what it checks, and how to use it
in another mod's repository: it is one file, with nothing to install but Python 3.9 or later.

From the repository's root:

    python3 xmlcheck.py [--mod DIR] [--version-file FILE ...] [PATH ...]

With no PATH it checks every file git lists, committed or not, except those git ignores (every file under the current
folder outside a git repository); with PATHs, the files and folders given. Every XML file must be well-formed, as must
project files (.csproj, .props, .targets) and XSL. Each folder holding About/About.xml is a mod, and its files are
checked by where they are, as the game reads them: About.xml, Manifest.xml, LoadFolders.xml, Keyed and DefInjected
translations, Defs and Patches.

--mod names the mod the version files belong to (by default the only folder with About/About.xml); --version-file a
.csproj or .props whose <Version> must be that mod's version, with About.xml's <modVersion> and Manifest.xml's
<version>. It prints one problem a line, as path:line: message, and exits 1 if there are any, 2 on a wrong argument.
"""

import argparse
import os
import re
import subprocess
import sys
import xml.parsers.expat
from pathlib import Path

XML_SUFFIXES = {
    ".xml",
    ".xsl",
    ".xslt",
    ".csproj",
    ".props",
    ".targets",
    ".resx",
    ".nuspec",
}
ROOTS = {
    ".csproj": "Project",
    ".props": "Project",
    ".targets": "Project",
    ".resx": "root",
    ".nuspec": "package",
}

# The elements the game reads in About.xml, by what each holds.
ABOUT_TEXT = {
    "packageId",
    "name",
    "shortName",
    "author",
    "modIconPath",
    "modVersion",
    "url",
    "description",
    "steamAppId",
}
ABOUT_LISTS = {
    "authors",
    "supportedVersions",
    "loadBefore",
    "loadAfter",
    "incompatibleWith",
    "forceLoadBefore",
    "forceLoadAfter",
}
PACKAGE_LISTS = {
    "loadBefore",
    "loadAfter",
    "incompatibleWith",
    "forceLoadBefore",
    "forceLoadAfter",
}
BY_VERSION = {
    "descriptionsByVersion",
    "modDependenciesByVersion",
    "loadBeforeByVersion",
    "loadAfterByVersion",
    "incompatibleWithByVersion",
}
ABOUT_OBSOLETE = {"targetVersion": "the game ignores it: use <supportedVersions>"}
ABOUT_REQUIRED = ("name", "packageId", "description", "supportedVersions")
DEPENDENCY_ELEMENTS = {
    "packageId",
    "displayName",
    "downloadUrl",
    "steamWorkshopUrl",
    "alternativePackageIds",
}
# Manifest.xml is read by mod managers, such as Fluffy's Mod Manager, not by the game.
MANIFEST_TEXT = {
    "identifier",
    "version",
    "manifestUri",
    "downloadUri",
    "showCrossPromotions",
}
MANIFEST_LISTS = {
    "targetVersions",
    "dependencies",
    "incompatibleWith",
    "loadBefore",
    "loadAfter",
    "suggests",
}

GAME_VERSION = re.compile(r"[0-9]+\.[0-9]+")
VERSION_TAG = re.compile(r"v[0-9]+\.[0-9]+")
ARGUMENT = re.compile(r"\s*([A-Za-z0-9]+)(?:_[A-Za-z0-9]+)*\s*")
FUNCTION = re.compile(r"\s*[A-Za-z][A-Za-z0-9]*\s*:")


class Node:
    """An element, with the line it starts on, its attributes, the text directly in it, and its child elements."""

    __slots__ = ("attrs", "children", "line", "parts", "tag")

    def __init__(self, tag, attrs, line):
        self.tag, self.attrs, self.line, self.parts, self.children = (
            tag,
            attrs,
            line,
            [],
            [],
        )

    @property
    def text(self):
        return "".join(self.parts).strip()

    def find(self, tag):
        return next((c for c in self.children if c.tag == tag), None)


class Malformed(Exception):
    def __init__(self, line, message):
        super().__init__(message)
        self.line = line


def parse(data):
    """The document's root element; raises Malformed with the line where it isn't well-formed XML."""
    parser = xml.parsers.expat.ParserCreate()
    stack, top = [], []

    def start(tag, attrs):
        node = Node(tag, attrs, parser.CurrentLineNumber)
        (stack[-1].children if stack else top).append(node)
        stack.append(node)

    def text(data):
        if stack:
            stack[-1].parts.append(data)

    parser.StartElementHandler = start
    parser.EndElementHandler = lambda tag: stack.pop()
    parser.CharacterDataHandler = text
    try:
        parser.Parse(data, True)
    except xml.parsers.expat.ExpatError as e:
        raise Malformed(
            e.lineno,
            f"not well-formed XML: {xml.parsers.expat.ErrorString(e.code)}, column {e.offset + 1}",
        ) from None
    return top[0]


def valid_package_id(value):
    """Whether the game takes a package ID: 1 to 60 letters, digits and dots, with a dot, not first or last, and never
    two in a row."""
    return (
        0 < len(value) <= 60
        and all(c.isascii() and (c.isalnum() or c == ".") for c in value)
        and "." in value
        and not value.startswith(".")
        and not value.endswith(".")
        and ".." not in value
    )


def is_url(value, schemes=("https://", "http://")):
    return (
        value.startswith(schemes)
        and " " not in value
        and len(value) > max(len(s) for s in schemes)
    )


class Checker:
    def __init__(self):
        self.problems = []

    def add(self, path, line, message, also=()):
        """A problem at a line of a file. also names the other files or folders it involves, such as the file that
        gave a key first, so that it is reported when any of them is checked."""
        self.problems.append((str(path), line, message, tuple(str(a) for a in also)))

    def children(self, path, node, known, obsolete=None):
        """Each child known and given once; returns them by tag."""
        found = {}
        for child in node.children:
            if obsolete and child.tag in obsolete:
                self.add(
                    path,
                    child.line,
                    f"<{child.tag}> is obsolete: {obsolete[child.tag]}",
                )
            elif child.tag not in known:
                self.add(
                    path,
                    child.line,
                    f"<{node.tag}> has an element <{child.tag}> it doesn't take",
                )
            elif child.tag in found:
                self.add(path, child.line, f"<{child.tag}> is given more than once")
            else:
                found[child.tag] = child
        return found

    def items(self, path, node, package_ids=False):
        """The text of a list's <li> items, each one there, not empty and not given twice."""
        values, seen = [], set()
        for child in node.children:
            if child.tag != "li":
                self.add(
                    path, child.line, f"<{node.tag}> holds <{child.tag}>, not <li>"
                )
                continue
            value = child.text
            if not value:
                self.add(path, child.line, f"an empty <li> in <{node.tag}>")
                continue
            if package_ids and not valid_package_id(value):
                self.add(
                    path,
                    child.line,
                    f"{value!r} in <{node.tag}> isn't a package ID the game takes",
                )
            key = value.lower() if package_ids else value
            if key in seen:
                self.add(path, child.line, f"{value} is given twice in <{node.tag}>")
            seen.add(key)
            values.append(value)
        return values

    # ----- About.xml

    def about(self, path, root, folders):
        """Returns the mod's package ID and version, for the checks across files."""
        if root.tag != "ModMetaData":
            self.add(path, root.line, f"the root is <{root.tag}>, not <ModMetaData>")
            return None, None
        found = self.children(
            path,
            root,
            ABOUT_TEXT | ABOUT_LISTS | {"modDependencies"} | BY_VERSION,
            ABOUT_OBSOLETE,
        )
        for tag in ABOUT_REQUIRED:
            if tag not in found:
                self.add(path, root.line, f"<{tag}> is missing")
        if "author" not in found and "authors" not in found:
            self.add(path, root.line, "<author> or <authors> is missing")
        elif "author" not in found and not any(
            li.text for li in found["authors"].children
        ):
            self.add(path, found["authors"].line, "<authors> lists no author")
        for tag in ABOUT_TEXT & set(found):
            if found[tag].children:
                self.add(path, found[tag].line, f"<{tag}> holds elements, not text")
            elif not found[tag].text:
                self.add(path, found[tag].line, f"<{tag}> is empty")
        own = found["packageId"].text if "packageId" in found else ""
        if own and not valid_package_id(own):
            self.add(
                path,
                found["packageId"].line,
                f"the package ID {own!r} isn't one the game takes: letters, digits and dots, as Author.ModName",
            )
        if "ludeon" in own.lower():
            self.add(
                path,
                found["packageId"].line,
                "the package ID has the word Ludeon, which the game keeps for its own content",
            )
        if "url" in found and found["url"].text and not is_url(found["url"].text):
            self.add(
                path,
                found["url"].line,
                f"<url> isn't a web address: {found['url'].text!r}",
            )
        if "steamAppId" in found and not found["steamAppId"].text.isdigit():
            self.add(path, found["steamAppId"].line, "<steamAppId> isn't a number")
        lists = {}
        for tag in ABOUT_LISTS & set(found):
            lists[tag] = self.items(path, found[tag], package_ids=tag in PACKAGE_LISTS)
        versions = lists.get("supportedVersions")
        if versions is not None:
            if not versions and not found["supportedVersions"].children:
                self.add(
                    path,
                    found["supportedVersions"].line,
                    "<supportedVersions> lists no version",
                )
            for li in found["supportedVersions"].children:
                if li.text and not GAME_VERSION.fullmatch(li.text):
                    self.add(
                        path,
                        li.line,
                        f"the version {li.text!r} isn't the game's major.minor, as 1.6",
                    )
            mod = str(path)[: -len("About/About.xml")]
            for folder in sorted(folders - set(versions)):
                self.add(
                    path,
                    found["supportedVersions"].line,
                    f"the mod has a folder {folder}, a version <supportedVersions> doesn't list",
                    also=[mod + folder],
                )
        # Each list as the game reads it, by tag: (the values, the line it comes from).
        plain = {
            tag: (lists.get(tag, []), found[tag].line if tag in found else root.line)
            for tag in PACKAGE_LISTS
        }
        plain["modDependencies"] = (
            self.dependencies(path, found["modDependencies"], own)
            if "modDependencies" in found
            else [],
            found["modDependencies"].line if "modDependencies" in found else root.line,
        )
        overrides = {}
        for tag in BY_VERSION & set(found):
            by_version = self.by_version(path, found[tag], own)
            # Marked IsNull, the whole element is null, and the game reads the plain list for every version.
            null = found[tag].attrs.get("IsNull", "").lower() == "true"
            if tag != "descriptionsByVersion" and not null:
                overrides[tag[: -len("ByVersion")]] = by_version
        for tag in PACKAGE_LISTS & set(lists):
            for value in lists[tag]:
                if own and value.lower() == own.lower():
                    self.add(path, found[tag].line, f"<{tag}> names this mod itself")
        # The game reads a <...ByVersion> element's entry for the version it runs, even an empty one, in place of
        # the plain list, so the lists must agree for each version, as the game reads them.
        for version in versions or [None]:
            read = dict(plain)
            for tag, by_version in overrides.items():
                if version is not None and by_version.get(version) is not None:
                    read[tag] = by_version[version]
            changed = any(read[tag] is not plain[tag] for tag in read)
            where = f", for {version}" if changed else ""
            incompatible = {v.lower() for v in read["incompatibleWith"][0]}
            for tag in ("modDependencies", "loadAfter", "loadBefore"):
                for value in read[tag][0]:
                    if value.lower() in incompatible:
                        self.add(
                            path,
                            read["incompatibleWith"][1],
                            f"{value} is in <incompatibleWith> and also needed or ordered against{where}",
                        )
            for first, second in (
                ("loadBefore", "loadAfter"),
                ("forceLoadBefore", "forceLoadAfter"),
            ):
                for value in sorted(
                    {v.lower() for v in read[first][0]}
                    & {v.lower() for v in read[second][0]}
                ):
                    self.add(
                        path,
                        read[first][1],
                        f"{value} is in both <{first}> and <{second}>{where}",
                    )
        version = found["modVersion"].text if "modVersion" in found else None
        return own, version

    def dependencies(self, path, node, own):
        names = []
        for li in node.children:
            if li.tag != "li":
                self.add(path, li.line, f"<{node.tag}> holds <{li.tag}>, not <li>")
                continue
            parts = self.children(path, li, DEPENDENCY_ELEMENTS)
            package_id = parts["packageId"].text if "packageId" in parts else ""
            if not package_id:
                self.add(path, li.line, "a dependency without a <packageId>")
            elif not valid_package_id(package_id):
                self.add(
                    path,
                    parts["packageId"].line,
                    f"the dependency {package_id!r} isn't a package ID the game takes",
                )
            elif package_id.lower() in (n.lower() for n in names):
                self.add(path, li.line, f"the dependency {package_id} is given twice")
            elif own and package_id.lower() == own.lower():
                self.add(path, li.line, "the mod depends on itself")
            names.append(package_id)
            if not ("displayName" in parts and parts["displayName"].text):
                self.add(
                    path, li.line, f"the dependency {package_id} has no <displayName>"
                )
            links = [
                parts[t].text
                for t in ("downloadUrl", "steamWorkshopUrl")
                if t in parts and parts[t].text
            ]
            if not links and "ludeon" not in package_id.lower():
                self.add(
                    path,
                    li.line,
                    f"the dependency {package_id} has neither <downloadUrl> nor <steamWorkshopUrl>",
                )
            if (
                "downloadUrl" in parts
                and parts["downloadUrl"].text
                and not is_url(parts["downloadUrl"].text)
            ):
                self.add(
                    path, parts["downloadUrl"].line, "<downloadUrl> isn't a web address"
                )
            if (
                "steamWorkshopUrl" in parts
                and parts["steamWorkshopUrl"].text
                and not is_url(parts["steamWorkshopUrl"].text, ("steam://", "https://"))
            ):
                self.add(
                    path,
                    parts["steamWorkshopUrl"].line,
                    "<steamWorkshopUrl> isn't a steam:// or https:// address",
                )
            if "alternativePackageIds" in parts:
                self.items(path, parts["alternativePackageIds"], package_ids=True)
        return names

    def by_version(self, path, node, own):
        """The lists a <...ByVersion> element gives, by version, as the game reads them, each with the line it starts
        on: the version from the element's name without its v, the first of a version only, and one marked IsNull
        as None, as the game then keeps the plain list."""
        found = {}
        for child in node.children:
            if not VERSION_TAG.fullmatch(child.tag):
                self.add(
                    path,
                    child.line,
                    f"<{node.tag}> holds <{child.tag}>, not a version as <v1.6>",
                )
                continue
            version = child.tag[1:]
            if version in found:
                self.add(
                    path, child.line, f"<{child.tag}> is given twice in <{node.tag}>"
                )
                continue
            if node.tag == "descriptionsByVersion":
                if not child.text:
                    self.add(path, child.line, f"<{child.tag}> is empty")
                values = None
            elif node.tag == "modDependenciesByVersion":
                values = self.dependencies(path, child, own)
            else:
                values = self.items(path, child, package_ids=True)
            null = child.attrs.get("IsNull", "").lower() == "true"
            found[version] = None if null else (values, child.line)
        return found

    # ----- Manifest.xml

    def manifest(self, path, root):
        if root.tag != "Manifest":
            self.add(path, root.line, f"the root is <{root.tag}>, not <Manifest>")
            return None
        found = self.children(path, root, MANIFEST_TEXT | MANIFEST_LISTS)
        for tag in ("identifier", "version"):
            if tag not in found or not found[tag].text:
                self.add(path, root.line, f"<{tag}> is missing or empty")
        for tag in ("manifestUri", "downloadUri"):
            if tag in found and not is_url(found[tag].text):
                self.add(path, found[tag].line, f"<{tag}> isn't a web address")
        for tag in MANIFEST_LISTS & set(found):
            self.items(path, found[tag])
        return found["version"].text if "version" in found else None

    # ----- LoadFolders.xml, Defs, Patches

    def load_folders(self, path, root, prefix, files):
        if root.tag != "loadFolders":
            self.add(path, root.line, f"the root is <{root.tag}>, not <loadFolders>")
            return
        for child in root.children:
            if not VERSION_TAG.fullmatch(child.tag) and child.tag != "default":
                self.add(
                    path,
                    child.line,
                    f"<{child.tag}> isn't a version, as <v1.6>, or <default>",
                )
            for li in child.children:
                if li.tag != "li":
                    self.add(path, li.line, f"<{child.tag}> holds <{li.tag}>, not <li>")
                    continue
                folder = li.text.strip("/")
                if folder and not any(
                    f.startswith(f"{prefix}{folder}/") for f in files
                ):
                    self.add(path, li.line, f"the folder {folder!r} isn't in the mod")

    def defs(self, path, root, seen):
        if root.tag != "Defs":
            self.add(path, root.line, f"the root is <{root.tag}>, not <Defs>")
            return
        for node in root.children:
            name = node.find("defName")
            if name is None:
                if node.attrs.get("Abstract", "").lower() != "true":
                    self.add(
                        path,
                        node.line,
                        f"a <{node.tag}> with no <defName>, and not Abstract",
                    )
                continue
            if not name.text:
                self.add(path, name.line, "an empty <defName>")
                continue
            key = (node.tag, name.text)
            if key in seen:
                self.add(
                    path,
                    name.line,
                    f"the {node.tag} {name.text} is defined twice, first in {seen[key][0]}:{seen[key][1]}",
                    also=[seen[key][0]],
                )
            seen.setdefault(key, (path, name.line))

    def patches(self, path, root):
        if root.tag != "Patch":
            self.add(path, root.line, f"the root is <{root.tag}>, not <Patch>")
            return
        for node in root.children:
            if node.tag != "Operation":
                self.add(
                    path, node.line, f"<Patch> holds <{node.tag}>, not <Operation>"
                )
            elif not node.attrs.get("Class"):
                self.add(path, node.line, "an <Operation> with no Class")

    # ----- Translations

    def keyed(self, path, root, keys):
        if root.tag != "LanguageData":
            self.add(path, root.line, f"the root is <{root.tag}>, not <LanguageData>")
            return
        for node in root.children:
            if node.children:
                self.add(path, node.line, f"{node.tag} holds elements, not text")
            elif not node.text:
                self.add(path, node.line, f"{node.tag} is empty")
            if node.tag in keys:
                self.add(
                    path,
                    node.line,
                    f"{node.tag} is given twice, first in {keys[node.tag][0]}",
                    also=[keys[node.tag][2]],
                )
                continue
            keys[node.tag] = (f"{path}:{node.line}", node.text, path, node.line)
            for problem in grammar_problems(node.text):
                self.add(path, node.line, f"{node.tag}: {problem}")

    def def_injected(self, path, root, keys):
        if root.tag != "LanguageData":
            self.add(path, root.line, f"the root is <{root.tag}>, not <LanguageData>")
            return
        for node in root.children:
            for li in node.children:
                if li.tag != "li":
                    self.add(path, li.line, f"{node.tag} holds <{li.tag}>, not <li>")
            if not node.children and not node.text:
                self.add(path, node.line, f"{node.tag} is empty")
            if node.tag in keys:
                self.add(
                    path,
                    node.line,
                    f"{node.tag} is given twice, first in {keys[node.tag][0]}:{keys[node.tag][1]}",
                    also=[keys[node.tag][0]],
                )
            keys.setdefault(node.tag, (path, node.line))

    def languages(self, keyed):
        """Each translation's keys and arguments against English's. The game reads a language's files at the mod's
        top and in the folder for its version, so a translation in 1.6/ follows English there and at the top, and one
        at the top follows English anywhere."""
        english = {
            w: keys for (w, language), keys in keyed.items() if language == "English"
        }
        for (where, language), keys in sorted(keyed.items()):
            if language == "English" or not keys:
                continue
            folders = [where, "."] if where != "." else ["."] + sorted(english)
            known = {}  # English's keys, those of the first folder listed winning
            for folder in reversed(folders):
                known.update(english.get(folder, {}))
            if not known:
                _, _, path, line = min(keys.values(), key=lambda e: (e[2], e[3]))
                self.add(
                    path, line, f"a {language} translation with no English to follow"
                )
                continue
            english_files = sorted({entry[2] for entry in known.values()})
            for key, (_, text, path, line) in sorted(keys.items()):
                if key not in known:
                    self.add(
                        path, line, f"{key} isn't an English key", also=english_files
                    )
                    continue
                wanted, given = arguments(known[key][1]), arguments(text)
                if given - wanted:
                    self.add(
                        path,
                        line,
                        f"{key} uses arguments English doesn't: {', '.join(sorted(given - wanted))}",
                        also=[known[key][2]],
                    )
                if wanted - given:
                    self.add(
                        path,
                        line,
                        f"{key} leaves out English's arguments: {', '.join(sorted(wanted - given))}",
                        also=[known[key][2]],
                    )


def spans(text):
    """Each {...} in a text, nested ones too, as the text inside; and what is unbalanced."""
    found, problems, open_at = [], [], []
    for i, c in enumerate(text):
        if c == "{":
            open_at.append(i)
        elif c == "}":
            if not open_at:
                problems.append("a } with no { before it")
            else:
                found.append(text[open_at.pop() + 1 : i])
    if open_at:
        problems.append("a { that isn't closed")
    return found, problems


def top_level(text, char):
    """Where char appears in text outside any {...}."""
    depth, places = 0, []
    for i, c in enumerate(text):
        depth += c == "{"
        depth -= c == "}"
        if c == char and depth == 0:
            places.append(i)
    return places


def grammar_problems(text):
    """What in a translated text the game can't read as an argument, as {NAME} or {NAME_definite}, a choice, as
    {COUNT_multiple ? times : time}, or a function, as {lookup: ...}."""
    found, problems = spans(text)
    for inside in found:
        if not inside.strip():
            problems.append("an empty {}")
        elif FUNCTION.match(inside):
            continue
        else:
            question = top_level(inside, "?")
            head = inside[: question[0]] if question else inside
            if not ARGUMENT.fullmatch(head):
                problems.append(
                    f"{{{inside}}} isn't an argument, a choice or a function"
                )
            elif question and not [
                p for p in top_level(inside, ":") if p > question[0]
            ]:
                problems.append(f"{{{inside}}} has a ? with no : after it")
    return problems


def arguments(text):
    """The arguments a text uses, by name, without the grammar after an underscore ({PAWN_definite} is PAWN), and
    without functions: a translation may use other grammar and functions, in another order."""
    names, _ = spans(text)
    return {
        m.group(1)
        for inside in names
        if not FUNCTION.match(inside) and (m := ARGUMENT.match(inside))
    }


# ----- Files


def listed_files(root):
    """The files git lists, committed or not, but for those it ignores; outside a repository, every file but hidden
    ones and build output."""
    done = subprocess.run(
        [
            "git",
            "-C",
            str(root),
            "ls-files",
            "-z",
            "--cached",
            "--others",
            "--exclude-standard",
        ],
        capture_output=True,
        check=False,
    )
    if done.returncode == 0:
        names = [os.fsdecode(n) for n in done.stdout.split(b"\0") if n]
        return sorted({n for n in names if (Path(root) / n).is_file()})
    files = []
    for folder, dirs, names in os.walk(root):
        dirs[:] = [d for d in dirs if not d.startswith(".") and d not in ("bin", "obj")]
        files += [
            os.path.relpath(os.path.join(folder, n), root).replace(os.sep, "/")
            for n in names
        ]
    return sorted(files)


def version_of(path, data):
    """The <Version> a project file gives, which must be given once."""
    root = parse(data)
    found = [n for n in walk(root) if n.tag == "Version"]
    if len(found) != 1:
        raise Malformed(root.line, f"<Version> is given {len(found)} times, not once")
    return found[0].text


def walk(node):
    yield node
    for child in node.children:
        yield from walk(child)


def from_root(root, given):
    """A path given on the command line, absolute or from root, as a path from root, as git lists files: "." for
    root itself, and "../" first for one outside it."""
    path = Path(given) if Path(given).is_absolute() else Path(root) / given
    return Path(os.path.relpath(path.resolve(), Path(root).resolve())).as_posix()


def selection(root, paths, files):
    """The files and folders paths name, from root, as prefixes of the files' paths ("" for all of them)."""
    selected = []
    for given in paths:
        path = Path(given) if Path(given).is_absolute() else Path(root) / given
        if not path.exists():
            raise ValueError(f"{given} doesn't exist")
        relative = from_root(root, given)
        if relative == ".." or relative.startswith("../"):
            raise ValueError(f"{given} is outside {Path(root).resolve()}")
        prefix = "" if relative == "." else relative
        if prefix and not any(f == prefix or f.startswith(prefix + "/") for f in files):
            raise ValueError(
                f"{given} holds no file the check reads; git may ignore it"
            )
        selected.append(prefix)
    return selected


def check(root=".", paths=None, mod=None, version_files=()):
    """Every problem in the repository at root, as (path, line, message). paths limits the problems to those in
    these files and folders, while every file is still read, so that a mod's files are checked together."""
    root = Path(root)
    files = listed_files(root)
    selected = selection(root, paths, files) if paths else [""]
    mods = sorted(
        "." if f == "About/About.xml" else f[: -len("/About/About.xml")]
        for f in files
        if f == "About/About.xml" or f.endswith("/About/About.xml")
    )
    checker = Checker()
    parsed = {}
    for name in files:
        suffix = Path(name).suffix.lower()
        if suffix not in XML_SUFFIXES:
            continue
        data = (root / name).read_bytes()
        try:
            parsed[name] = parse(data)
        except Malformed as e:
            checker.add(name, e.line, str(e))
            continue
        declared = re.match(
            rb"<\?xml[^>]*encoding=[\"']([^\"']+)", data.lstrip(b"\xef\xbb\xbf")
        )
        if declared and declared.group(1).decode().lower() not in ("utf-8", "utf8"):
            checker.add(
                name,
                1,
                f"the encoding is {declared.group(1).decode()}, not UTF-8 as the game reads it",
            )
        expected = ROOTS.get(suffix)
        tag = parsed[name].tag
        if expected and tag != expected:
            checker.add(
                name, parsed[name].line, f"the root is <{tag}>, not <{expected}>"
            )
        if suffix in (".xsl", ".xslt") and tag.split(":")[-1] not in (
            "stylesheet",
            "transform",
        ):
            checker.add(
                name, parsed[name].line, f"the root is <{tag}>, not an XSL stylesheet"
            )

    versions_by_mod = {}
    version_paths = {}  # the files each mod's versions come from
    for folder in mods:
        prefix = "" if folder == "." else folder + "/"
        inside = [f[len(prefix) :] for f in files if f.startswith(prefix)]
        top_folders = {
            f.split("/")[0]
            for f in inside
            if "/" in f and GAME_VERSION.fullmatch(f.split("/")[0])
        }
        if "LoadFolders.xml" in inside:
            top_folders = set()  # the folders it lists, which it checks, may be any
        versions = {}
        version_paths[folder] = []
        defs_seen = {}
        keyed = {}
        injected = {}
        for relative in inside:
            name = prefix + relative
            node = parsed.get(name)
            if node is None:
                continue
            parts = relative.split("/")
            # Defs, Patches and Languages, at the mod's top or in a folder for a version, as 1.6/Defs
            versioned = len(parts) > 1 and parts[1] in ("Defs", "Patches", "Languages")
            base = parts[1:] if versioned else parts
            where = parts[0] if versioned else "."
            if relative == "About/About.xml":
                _, version = checker.about(name, node, top_folders)
                versions["About/About.xml <modVersion>"] = version
                version_paths[folder].append(name)
            elif relative == "About/Manifest.xml":
                versions["About/Manifest.xml <version>"] = checker.manifest(name, node)
                version_paths[folder].append(name)
            elif relative == "LoadFolders.xml":
                checker.load_folders(name, node, prefix, files)
            elif base[0] == "Defs" and relative.endswith(".xml"):
                checker.defs(name, node, defs_seen.setdefault(where, {}))
            elif base[0] == "Patches" and relative.endswith(".xml"):
                checker.patches(name, node)
            elif base[0] == "Languages" and len(base) >= 4 and base[2] == "Keyed":
                checker.keyed(name, node, keyed.setdefault((where, base[1]), {}))
            elif base[0] == "Languages" and len(base) >= 5 and base[2] == "DefInjected":
                checker.def_injected(
                    name, node, injected.setdefault((where, base[1], base[3]), {})
                )
        checker.languages(keyed)
        versions_by_mod[folder] = versions

    if version_files:
        if mod is None:
            if len(mods) != 1:
                raise ValueError(
                    f"give --mod: there are {len(mods)} folders with About/About.xml, {', '.join(mods)}"
                )
            mod = mods[0]
        mod = from_root(root, mod)
        if mod not in versions_by_mod:
            raise ValueError(f"{mod} has no About/About.xml")
        versions = versions_by_mod[mod]
        for given in version_files:
            # From root, as the selection is, so that naming the file finds a problem with its version.
            name = from_root(root, given)
            version_paths[mod].append(name)
            try:
                versions[f"{name} <Version>"] = version_of(
                    name, (root / given).read_bytes()
                )
            except Malformed as e:
                checker.add(name, e.line, str(e))
            except OSError as e:
                checker.add(name, 1, f"can't be read: {e.strerror}")
    for folder, versions in versions_by_mod.items():
        given = {where: v for where, v in versions.items() if v is not None}
        where = f"{folder}/About/About.xml" if folder != "." else "About/About.xml"
        if len(set(given.values())) > 1:
            listed = "; ".join(
                f"{w}: {v if v is not None else 'none'}" for w, v in versions.items()
            )
            checker.add(
                where, 1, f"the version differs: {listed}", also=version_paths[folder]
            )
        elif given and len(given) < len(versions):
            missing = ", ".join(w for w, v in versions.items() if v is None)
            value = next(iter(given.values()))
            checker.add(
                where,
                1,
                f"the version, {value}, isn't given in {missing}",
                also=version_paths[folder],
            )

    def chosen(path, related):
        """Whether a problem at path, also involving the related files and folders, is in the selection."""
        return any(
            not w
            or path == w
            or path.startswith(w + "/")
            or any(
                r == w or r.startswith(w + "/") or w.startswith(r + "/")
                for r in related
            )
            for w in selected
        )

    problems = {p[:3] for p in checker.problems if chosen(p[0], p[3])}
    return sorted(problems, key=lambda p: (p[0], p[1], p[2]))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument(
        "paths",
        nargs="*",
        metavar="PATH",
        help="files and folders to check (default: all)",
    )
    parser.add_argument("--mod", help="the mod folder the version files belong to")
    parser.add_argument(
        "--version-file",
        action="append",
        default=[],
        metavar="FILE",
        help="a .csproj or .props whose <Version> is the mod's",
    )
    args = parser.parse_args(argv)
    try:
        problems = check(".", args.paths, args.mod, args.version_file)
    except ValueError as e:
        print(f"xmlcheck: {e}", file=sys.stderr)
        return 2
    for path, line, message in problems:
        print(f"{path}:{line}: {message}")
    print(f"xmlcheck: {len(problems)} problem(s)", file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
