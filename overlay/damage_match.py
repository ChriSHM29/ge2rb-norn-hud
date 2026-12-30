"""
Who took the HP that enemies lost. Nothing here is worked out: it only counts what the game says.

- Solo or hosting, the game takes the HP itself, so it knows who took it and how much: `ExactDamage`.
- A guest sends its own hits to the host and only gets back the HP that is left. So its game knows its own damage and the
  total of the party, and there is nothing to tell the others apart: `GuestDamage`.
"""
from __future__ import annotations

from dataclasses import dataclass, field
from typing import Callable, Iterable, Optional

# HP looked at and not told by then never will be
SETTLE_SEC = 0.2
# While an enemy is still appearing, the game takes its HP and gives it all back at once: that hit took nothing
UNDO_SEC = 0.3
# Frames between two ticks of poison
POISON_TICK = 60
# From sending a hit to the host until its HP comes back
ANSWER_SEC = 1.5
# The game of a guest also ticks the poison, and then the host corrects it. More than this is HP given back
FLICKER_SEC = 1.0

WEAPON_BLADE = 1
WEAPON_GUN = 2


@dataclass
class Hit:
    slot: int
    weapon: int = 0  # 0 if it is not known
    tier: Optional[int] = None  # 0..3, the last two for a good spot
    card: bytes = field(default=b"", compare=False, repr=False)  # all that the game has of it, for the combat log


@dataclass
class Loss:
    """HP that the game took from an enemy. Without a hit, the game does not say who."""

    at: float
    enemy: int
    hit: Optional[Hit]
    before: int
    after: int
    poison: bool = False
    damage: int = 0  # before cutting it to the HP left
    poison_before: int = 0  # frames of poison that the enemy had left
    poison_after: int = 0


@dataclass
class Sent:
    """A hit of this computer on its way to the host, with the damage that this game computed."""

    at: float
    enemy: int
    hit: Hit
    damage: int
    taken: int = 0  # of the HP that the enemy lost since


@dataclass
class Credit:
    """Damage for the slot of a hit, or of the hit that put the poison. Without a hit, the game does not say who."""

    hit: Optional[Hit]
    amount: int
    at: float
    poison: bool = False


def _nobody(what: str, at: float, enemy: int, **more):
    """Without a combat log."""


class ExactDamage:
    """Counts what the game says it took."""

    def __init__(self, say: Callable = _nobody):
        self._say = say
        self.waiting: list[Loss] = []
        self.untold = 0  # HP lost without the game saying it. It should stay at 0
        self._left: dict[int, int] = {}  # HP of each enemy as the game last said
        self._odd: dict[int, float] = {}  # since when the HP looked at is not that one
        self._poison: dict[int, tuple[Hit, int]] = {}  # of each enemy, the hit that put it and the frames it had left
        self._out: list[Credit] = []

    def clear(self):
        self.waiting.clear()
        self._out.clear()
        self.untold = 0

    def start(self, enemies: dict[int, int]):
        self._left = dict(enemies)
        self._odd.clear()
        self._poison.clear()

    def add(self, now: float, losses: Iterable[Loss], enemies: Iterable[tuple[int, int]]):
        """`enemies` has to be looked at after the losses were taken."""
        for loss in losses:
            self._undo(loss.enemy, loss.before)
            self._healed(loss.enemy, loss.before, loss.at)
            self._lost_untold(loss.enemy, loss.before, loss.at)
            self._left[loss.enemy] = loss.after
            self._odd.pop(loss.enemy, None)
            self._follow_poison(loss)
            if loss.after < loss.before:
                self.waiting.append(loss)
        for enemy, hp in enemies:
            self._undo(enemy, hp)
            if hp == self._left.setdefault(enemy, hp):
                self._odd.pop(enemy, None)
            # A hit between taking the losses and looking at the HP is told in the next look
            elif now - self._odd.setdefault(enemy, now) >= SETTLE_SEC:
                self._healed(enemy, hp, now)
                self._lost_untold(enemy, hp, now)
                self._left[enemy] = hp
                del self._odd[enemy]

    def _follow_poison(self, loss: Loss):
        """
        The poison is of the player whose hit started it or renewed it. It can also come from something that is not a hit,
        so each tick has to be the next one of the same poison: if not, nobody knows whose it is.
        """
        if not loss.poison:
            if loss.poison_after > loss.poison_before:
                self._poison.pop(loss.enemy, None)
                if loss.hit:
                    self._poison[loss.enemy] = loss.hit, loss.poison_after
                    self._say("poisoned", loss.at, loss.enemy, hit=loss.hit)
            return
        put_by, left = self._poison.get(loss.enemy, (None, 0))
        if put_by and loss.poison_after == left - POISON_TICK:
            loss.hit = put_by
            self._poison[loss.enemy] = put_by, loss.poison_after
        else:
            self._poison.pop(loss.enemy, None)

    def _undo(self, enemy: int, hp: int):
        """Forgets the last hits if the enemy is back to the very HP it had before them."""
        if hp <= self._left.get(enemy, hp):
            return
        mine = [loss for loss in self.waiting if loss.enemy == enemy]
        first = next((i for i, loss in enumerate(mine) if loss.before == hp), None)
        if first is not None:
            undone = mine[first:]
            self.waiting = [loss for loss in self.waiting if not any(loss is u for u in undone)]
            self._left[enemy] = hp
            for x in undone:
                self._say("undone", x.at, enemy, hit=x.hit, damage=x.damage, before=x.before, after=x.after)

    def _healed(self, enemy: int, hp: int, at: float):
        left = self._left.get(enemy, hp)
        if hp > left:
            self._say("healed", at, enemy, damage=hp - left, before=left, after=hp)

    def _lost_untold(self, enemy: int, hp: int, at: float):
        amount = self._left.get(enemy, hp) - hp
        if amount > 0:
            self.untold += amount
            self._out.append(Credit(None, amount, at))
            self._say("untold", at, enemy, before=hp + amount, after=hp, counted=amount)

    def settle(self, now: float, everything: bool = False) -> list[Credit]:
        out, self._out = self._out, []
        still = []
        for loss in self.waiting:
            if not everything and now - loss.at < UNDO_SEC:
                still.append(loss)
            else:
                amount = loss.before - loss.after
                out.append(Credit(loss.hit, amount, loss.at, loss.poison))
                self._say(
                    ("owned" if loss.hit else "poison") if loss.poison else "counted", loss.at, loss.enemy,
                    hit=loss.hit, damage=loss.damage, before=loss.before, after=loss.after, counted=amount,
                )  # fmt: skip
        self.waiting = still
        return out


class GuestDamage:
    """Counts your own hits with the damage your game computed, but never more than the enemy lost. The rest is of the others."""

    def __init__(self, say: Callable = _nobody):
        self._say = say
        self._sent: list[Sent] = []
        self._left: dict[int, int] = {}  # the lowest HP seen of each enemy
        self._higher: dict[int, float] = {}  # since when it has more than that
        self._lower: dict[int, list[tuple[float, int]]] = {}  # when it went lower and to how much, until it is sure
        self._free: dict[int, list[list]] = {}  # HP lost lately that no hit of yours took: [when, how much]
        self._out: list[Credit] = []

    def clear(self):
        self._sent.clear()
        self._free.clear()
        self._out.clear()

    def start(self, enemies: dict[int, int]):
        self._left = dict(enemies)
        self._higher.clear()
        self._lower.clear()
        self._free.clear()

    def add(self, now: float, sent: Iterable[Sent], enemies: Iterable[tuple[int, int]]):
        self._sent.extend(sent)
        for enemy, hp in enemies:
            left = self._left.setdefault(enemy, hp)
            steps = self._lower.setdefault(enemy, [])
            while steps and steps[-1][1] < hp:  # given back at once, so it was not lost
                steps.pop()
            if hp < (steps[-1][1] if steps else left):
                steps.append((now, hp))
            self._lose(enemy, now if hp else None)
            if hp <= left:
                self._higher.pop(enemy, None)
            elif now - self._higher.setdefault(enemy, now) >= FLICKER_SEC:
                self._say("healed", now, enemy, damage=hp - left, before=left, after=hp)
                self._left[enemy] = hp
                del self._higher[enemy]

    def _lose(self, enemy: int, now: Optional[float]):
        """Counts what it lost long enough ago, or all of it without `now`."""
        steps = self._lower[enemy]
        while steps and (now is None or now - steps[0][0] >= SETTLE_SEC):
            at, hp = steps.pop(0)
            amount = self._left[enemy] - hp
            self._left[enemy] = hp
            self._free.setdefault(enemy, []).append([at, amount])
            self._out.append(Credit(None, amount, at))  # of the others, until a hit of yours takes it
            self._say("rest", at, enemy, before=hp + amount, after=hp, counted=amount)

    def settle(self, now: float, everything: bool = False) -> list[Credit]:
        if everything:
            for enemy in self._lower:
                self._lose(enemy, None)
        out, self._out = self._out, []
        still = []
        for hit in self._sent:
            for lost in self._free.get(hit.enemy, ()):
                if lost[0] >= hit.at:
                    part = min(hit.damage - hit.taken, lost[1])
                    hit.taken += part
                    lost[1] -= part
            if hit.taken < hit.damage and not everything and now - hit.at < ANSWER_SEC:
                still.append(hit)
                continue
            what = "refused" if not hit.taken else "yours" if hit.taken == hit.damage else "part"
            self._say(what, hit.at, hit.enemy, hit=hit.hit, damage=hit.damage, counted=hit.taken)
            if hit.taken:
                out.append(Credit(None, -hit.taken, hit.at))
                out.append(Credit(hit.hit, hit.taken, hit.at))
        self._sent = still
        for enemy, lost in self._free.items():
            self._free[enemy] = [x for x in lost if x[1] and now - x[0] < ANSWER_SEC]
        return out
