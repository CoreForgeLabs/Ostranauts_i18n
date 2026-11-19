#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""game_path.py — единая точка поиска установки Ostranauts для toolchain.

Зачем: путь был зашит в двух десятках скриптов как F:\\Games\\Steam\\..., после
переезда установки скрипты молча смотрели в несуществующую папку. Здесь он
определяется один раз, по порядку:

  1. переменная окружения OSTRANAUTS_DIR (полный путь к корню игры);
  2. файл game_path.txt в корне репозитория (одна строка с путём);
  3. известные кандидаты по дискам и типовые Steam-библиотеки;
  4. сканирование steamapps/libraryfolders.vdf стандартных установок Steam.

Если игра не найдена, find_game() возвращает None, а require_game() бросает
исключение с понятным текстом: молчаливая работа по чужому пути больше
невозможна — именно из-за неё проверки качества пропускали реальные дефекты.
"""
import os
import re

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(TOOLS_DIR)
GAME_MARKER = os.path.join("Ostranauts_Data", "StreamingAssets", "data")


def _valid(path):
    return bool(path) and os.path.isdir(os.path.join(path, GAME_MARKER))


def _from_env():
    return os.environ.get("OSTRANAUTS_DIR") or os.environ.get("OSTRANAUTS_PATH")


def _from_file():
    p = os.path.join(ROOT, "game_path.txt")
    if not os.path.isfile(p):
        return None
    try:
        with open(p, encoding="utf-8-sig") as f:
            for line in f:
                line = line.strip()
                if line and not line.startswith("#"):
                    return line
    except OSError:
        return None
    return None


def _drive_candidates():
    out = []
    for letter in "CDEFGHIJ":
        root = letter + ":\\"
        if not os.path.isdir(root):
            continue
        out.extend([
            os.path.join(root, "Game", "steamapps", "steamapps", "common", "Ostranauts"),
            os.path.join(root, "Game", "steamapps", "common", "Ostranauts"),
            os.path.join(root, "Games", "Steam", "steamapps", "common", "Ostranauts"),
            os.path.join(root, "SteamLibrary", "steamapps", "common", "Ostranauts"),
            os.path.join(root, "steamapps", "common", "Ostranauts"),
        ])
    return out


def _steam_libraries():
    """Пути библиотек из steamapps/libraryfolders.vdf типовых установок Steam."""
    vdf_roots = [
        r"C:\Program Files (x86)\Steam\steamapps",
        r"C:\Program Files\Steam\steamapps",
        r"C:\Steam\steamapps",
    ]
    for letter in "CDEFGHIJ":
        vdf_roots.append(letter + ":\\Steam\\steamapps")
        vdf_roots.append(letter + ":\\SteamLibrary\\steamapps")
    found = []
    for vdf_root in vdf_roots:
        vdf = os.path.join(vdf_root, "libraryfolders.vdf")
        if not os.path.isfile(vdf):
            continue
        try:
            text = open(vdf, encoding="utf-8", errors="ignore").read()
        except OSError:
            continue
        for lib in re.findall(r'"path"\s+"([^"]+)"', text):
            found.append(os.path.join(lib.replace("\\\\", "\\"), "steamapps", "common", "Ostranauts"))
    return found


def find_game():
    """Корень установки игры или None."""
    for candidate in [_from_env(), _from_file()] + _drive_candidates() + _steam_libraries():
        if _valid(candidate):
            return os.path.normpath(candidate)
    return None


def require_game():
    game = find_game()
    if game is None:
        raise SystemExit(
            "не нашёл установку Ostranauts. Задай путь одним из способов:\n"
            "  - переменная окружения OSTRANAUTS_DIR;\n"
            "  - файл game_path.txt в корне репозитория (одна строка с путём);\n"
            "ожидается подпапка " + GAME_MARKER)
    return game


def data_dir():
    return os.path.join(require_game(), GAME_MARKER)


if __name__ == "__main__":
    game = find_game()
    print("ROOT: " + ROOT)
    print("игра: " + (game or "НЕ НАЙДЕНА"))
    if game:
        print("данные: " + os.path.join(game, GAME_MARKER))
