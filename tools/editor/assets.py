"""Artwork used by the standalone editor, from the existing desktop game."""
from pathlib import Path

GAME = Path(__file__).resolve().parents[2] / "src" / "Tavern.Game"


def files():
    town = GAME / "art" / "town"
    cast = {"keeper": "tavern_keeper", "fighter": "fighter_guard",
            "specialist": "specialist_maid_home", "cleric": "cleric_brewer",
            "scholar": "magic_user_cartographer"}
    return {
        "tavern.webp": town / "tavern.webp",
        "im-fell-english.ttf": GAME / "fonts" / "im-fell-english.ttf",
        "LICENSE-IMFellEnglish.txt": GAME / "fonts" / "LICENSE-IMFellEnglish.txt",
        **{f"{role}.png": town / "sprites" / f"{sprite}.png" for role, sprite in cast.items()},
    }
