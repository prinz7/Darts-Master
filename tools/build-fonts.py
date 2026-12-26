#!/usr/bin/env python3
"""Builds the fonts in src/DartsMaster.UI/Assets/Fonts from the installed Noto fonts.

Run this after changing Chinese or Japanese texts; a test reports missing characters.
Arabic and Devanagari are small and copied completely. The Chinese and Japanese fonts are
huge, so only the characters used in the texts are kept. Other characters, for example in
names, come from the fonts of the system.

Needs Linux with HarfBuzz (libharfbuzz-subset) and the packages fonts-noto-core and
fonts-noto-cjk (names on Debian and Ubuntu).
"""
import ctypes
import glob
import os
import shutil
import xml.etree.ElementTree as ElementTree

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "DartsMaster.UI")
TARGET = os.path.join(ROOT, "Assets", "Fonts")
NOTO = "/usr/share/fonts/truetype/noto"
CJK = "/usr/share/fonts/opentype/noto"
KANA = range(0x3000, 0x3100)
FULL_WIDTH = range(0xFF01, 0xFF5F)


def subset(source, index, characters, target):
    hb = ctypes.CDLL("libharfbuzz.so.0")
    hs = ctypes.CDLL("libharfbuzz-subset.so.0")
    pointer = ctypes.c_void_p
    for library, name, result, arguments in (
        (hb, "hb_blob_create_from_file", pointer, [ctypes.c_char_p]),
        (hb, "hb_face_create", pointer, [pointer, ctypes.c_uint]),
        (hb, "hb_set_add", None, [pointer, ctypes.c_uint]),
        (hb, "hb_face_reference_blob", pointer, [pointer]),
        (hb, "hb_blob_get_data", pointer, [pointer, ctypes.POINTER(ctypes.c_uint)]),
        (hs, "hb_subset_input_create_or_fail", pointer, []),
        (hs, "hb_subset_input_unicode_set", pointer, [pointer]),
        (hs, "hb_subset_or_fail", pointer, [pointer, pointer]),
    ):
        function = getattr(library, name)
        function.restype, function.argtypes = result, arguments
    face = hb.hb_face_create(hb.hb_blob_create_from_file(source.encode()), index)
    options = hs.hb_subset_input_create_or_fail()
    wanted = hs.hb_subset_input_unicode_set(options)
    for character in characters:
        hb.hb_set_add(wanted, character)
    result = hs.hb_subset_or_fail(face, options)
    if not result:
        raise SystemExit(f"Could not subset {source}")
    length = ctypes.c_uint()
    data = hb.hb_blob_get_data(hb.hb_face_reference_blob(result), ctypes.byref(length))
    with open(target, "wb") as file:
        file.write(ctypes.string_at(data, length.value))


def characters_of(code):
    values = ElementTree.parse(os.path.join(ROOT, "Resources", f"Strings.{code}.resx")).getroot().findall("data/value")
    with open(os.path.join(ROOT, "Language.cs"), encoding="utf-8") as names:
        text = "".join(value.text for value in values) + names.read()
    return {ord(c) for c in text if ord(c) >= 0x2E80} | set(KANA) | set(FULL_WIDTH)


os.makedirs(TARGET, exist_ok=True)
for old in glob.glob(os.path.join(TARGET, "*.?tf")):
    os.remove(old)
for weight in ("Regular", "Bold"):
    for script in ("Arabic", "Devanagari"):
        shutil.copyfile(f"{NOTO}/NotoSans{script}-{weight}.ttf", os.path.join(TARGET, f"NotoSans{script}-{weight}.ttf"))
    # Same characters, but Chinese and Japanese use different shapes for many of them.
    for index, name, code in ((2, "SC", "zh"), (0, "JP", "ja")):
        subset(f"{CJK}/NotoSansCJK-{weight}.ttc", index, characters_of(code), os.path.join(TARGET, f"NotoSans{name}-{weight}.otf"))
