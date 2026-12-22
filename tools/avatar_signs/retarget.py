"""Adapta os sinais do dicionário VLibras (esqueleto LAViD) ao esqueleto do brunette-t.glb.

Os dois esqueletos descansam em pose T com as palmas para baixo, então a rotação global de cada
osso passa de um para o outro como diferença em relação ao repouso. Depois disso:

* os dedos são realinhados, porque os dois modelos abrem os dedos em ângulos diferentes;
* os braços são resolvidos por IK para a mão tocar o mesmo ponto do rosto, do tronco ou da outra
  mão, já que as proporções dos corpos não são iguais;
* o polegar e o indicador são corrigidos para manter o contato entre os dedos (letras O, F, R...).
"""

from __future__ import annotations

import json
import re
import struct
from pathlib import Path

import numpy as np

SCALE = 0.123  # comprimento do braço de destino / de origem
ORIGIN_SRC = np.array([0.0, 2.735, -0.143])  # ponto médio dos ombros
ORIGIN_DST = np.array([0.0, 1.454, -0.022])

FINGERS = {  # sufixos dos ossos BnDedo1<lado><sufixo>, da base para a ponta
    "Pinky": ("", "006", "005"),
    "Ring": ("001", "008", "007"),
    "Middle": ("002", "010", "009"),
    "Index": ("003", "012", "011"),
    "Thumb": ("004", "014", "013"),
}
SPINE = (
    ("BnCol-01", "Spine"),
    ("BnCol-02", "Spine1"),
    ("BnCol-03", "Spine2"),
    ("BnPescoco", "Neck"),
    ("BnCabeca", "Head"),
)
# Pontos equivalentes na superfície dos dois corpos em repouso (medidos por raycast nas malhas).
LANDMARKS = {
    ("BnCabeca", "Head"): [
        ((0, 5.2, 0.3), (0, 1.755, 0.03)),
        ((0, 4.75, 0.75), (0, 1.675, 0.147)),
        ((0.217, 4.48, 0.7), (0.034, 1.634, 0.12)),
        ((0, 4.22, 1.0), (0, 1.598, 0.156)),
        ((0, 3.92, 0.78), (0, 1.57, 0.147)),
        ((0, 3.52, 0.65), (0, 1.533, 0.134)),
        ((0.5, 4.3, 0.1), (0.083, 1.62, 0.02)),
        ((0.38, 4.0, 0.55), (0.055, 1.58, 0.112)),
        ((0.45, 4.75, 0.458), (0.066, 1.67, 0.12)),
    ],
    ("BnPescoco", "Neck"): [((0, 3.2, 0.055), (0, 1.49, 0.065))],
    ("BnCol-03", "Spine2"): [
        ((0, 2.4, 0.386), (0, 1.405, 0.108)),
        ((0, 1.9, 0.541), (0, 1.34, 0.152)),
        ((0.45, 2.2, 0.409), (0.05, 1.38, 0.124)),
        ((0.9, 2.7, 0.204), (0.11, 1.44, 0.038)),
    ],
    ("BnCol-01", "Spine"): [
        ((0, 1.0, 0.53), (0, 1.217, 0.145)),
        ((0.5, 1.0, 0.382), (0.055, 1.217, 0.127)),
    ],
}


def normalize(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


def qmul(a, b):
    ax, ay, az, aw = np.moveaxis(a, -1, 0)
    bx, by, bz, bw = np.moveaxis(b, -1, 0)
    return np.stack(
        [
            aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz,
        ],
        -1,
    )


def qinv(q):
    return q * np.array([-1.0, -1.0, -1.0, 1.0])


def rotate(q, v):
    u = q[..., :3]
    t = 2 * np.cross(u, v)
    return v + q[..., 3:] * t + np.cross(u, t)


def between(a, b):
    a, b = normalize(a), normalize(b)
    return normalize(np.concatenate([np.cross(a, b), 1 + np.sum(a * b, -1, keepdims=True)], -1))


def nlerp(a, b, u):
    b = np.where(np.sum(a * b, -1, keepdims=True) < 0, -b, b)
    return normalize(a * (1 - u) + b * u)


HAND_AT_REST_Y = 1.1


class Rig:
    def __init__(self, path: Path):
        raw = path.read_bytes()
        size = struct.unpack("<I", raw[12:16])[0]
        nodes = json.loads(raw[20 : 20 + size])["nodes"]
        self.names = [n.get("name", "?").replace(".", "").replace(" ", "_") for n in nodes]
        self.index = {n: i for i, n in enumerate(self.names)}
        self.parent = [-1] * len(nodes)
        for i, node in enumerate(nodes):
            for child in node.get("children", []):
                self.parent[child] = i
        self.t = [np.array(n.get("translation", [0, 0, 0]), float) for n in nodes]
        self.r = [np.array(n.get("rotation", [0, 0, 0, 1]), float) for n in nodes]
        self.order: list[int] = []
        stack = [i for i, p in enumerate(self.parent) if p < 0]
        while stack:
            i = stack.pop()
            self.order.append(i)
            stack += nodes[i].get("children", [])
        self.rest_q, self.rest_p = self.fk({}, {}, 1)

    def fk(self, rotations, positions, frames):
        q, p = {}, {}
        for i in self.order:
            name = self.names[i]
            r = rotations.get(name, np.broadcast_to(self.r[i], (frames, 4)))
            t = positions.get(name, np.broadcast_to(self.t[i], (frames, 3)))
            if self.parent[i] < 0:
                q[name], p[name] = r, t
            else:
                parent = self.names[self.parent[i]]
                q[name] = qmul(q[parent], r)
                p[name] = p[parent] + rotate(q[parent], t)
        return q, p


def sample_clip(clip, fps, known):
    """Reamostra um AnimationClip do three.js em tempo uniforme."""
    count = max(2, round(clip["duration"] * fps) + 1)
    times = np.arange(count) / fps
    rotations, positions, morphs = {}, {}, {}
    for track in clip["tracks"]:
        key = np.array(track["times"], float)
        values = np.array(track["values"], float)
        if "[" in track["name"]:
            morphs[track["name"].split("[")[1][:-1]] = np.interp(times, key, values)
            continue
        bone, prop = track["name"].rsplit(".", 1)
        if bone not in known:
            continue
        if prop == "quaternion":
            values = values.reshape(-1, 4)
            flips = np.cumprod(np.where(np.sum(values[1:] * values[:-1], -1) < 0, -1, 1))
            values[1:] *= flips[:, None]
            rotations[bone] = normalize(
                np.stack([np.interp(times, key, values[:, j]) for j in range(4)], -1)
            )
        elif prop == "position":
            values = values.reshape(-1, 3)
            positions[bone] = np.stack([np.interp(times, key, values[:, j]) for j in range(3)], -1)
    return times, rotations, positions, morphs


def to_dst(p):
    return (p - ORIGIN_SRC) * SCALE + ORIGIN_DST


class Retargeter:
    def __init__(self, source: Path, target: Path):
        self.src, self.dst = Rig(source), Rig(target)
        self.anchors = []
        for (sb, tb), pairs in LANDMARKS.items():
            for a, b in pairs:
                for side in (1, -1) if a[0] else (1,):
                    mirror = np.array([side, 1, 1])
                    self.anchors.append(
                        (
                            sb,
                            rotate(qinv(self.src.rest_q[sb][0]), a * mirror - self.src.rest_p[sb][0]),
                            tb,
                            rotate(qinv(self.dst.rest_q[tb][0]), b * mirror - self.dst.rest_p[tb][0]),
                        )
                    )

    def _local(self, world, frames):
        out = {}
        for name, q in world.items():
            parent = self.dst.names[self.dst.parent[self.dst.index[name]]]
            pq = world.get(parent, np.broadcast_to(self.dst.rest_q[parent], (frames, 4)))
            out[name] = normalize(qmul(qinv(pq), q))
        return out

    def _src_hand(self, q, p, s, frames):
        """Punho e, por dedo, base, meio e ponta (o esqueleto de origem não tem osso de ponta)."""
        points = {"wrist": to_dst(p[f"BnMao{s}"])}
        for finger, suffixes in FINGERS.items():
            a, b, c = (f"BnDedo1{s}{x}" for x in suffixes)
            rest = self.src.rest_p[c][0] - self.src.rest_p[b][0]
            tip = rotate(q[c], np.broadcast_to(rotate(qinv(self.src.rest_q[c][0]), rest), (frames, 3)))
            points[finger] = [to_dst(x) for x in (p[a], p[b], p[c] + tip * 0.9)]
        return points

    def _dst_hand(self, p, side):
        points = {"wrist": p[f"{side}Hand"]}
        for finger in FINGERS:
            points[finger] = [p[f"{side}Hand{finger}{k}"] for k in (1, 2, 4)]
        return points

    def _bend(self, world, side, finger, joints, goal, amount, frames):
        """CCD curto: gira as juntas do dedo para levar a ponta até goal."""
        for _ in range(4 if len(joints) > 1 else 1):
            for j in joints:
                _, p = self.dst.fk(self._local(world, frames), {}, frames)
                pivot = p[f"{side}Hand{finger}{j}"]
                tip = p[f"{side}Hand{finger}4"]
                wanted = tip + (goal - tip) * amount
                turn = between(tip - pivot, wanted - pivot)
                identity = np.broadcast_to(np.array([0.0, 0, 0, 1]), turn.shape)
                # Limita cada passo para o dedo nunca dobrar para o lado errado.
                angle = 2 * np.arccos(np.clip(np.abs(turn[:, 3:]), 0, 1))
                turn = nlerp(identity, turn, np.minimum(1, 0.35 / np.maximum(angle, 1e-6)))
                for k in range(j, 4):
                    world[f"{side}Hand{finger}{k}"] = qmul(turn, world[f"{side}Hand{finger}{k}"])

    def __call__(self, clip, fps=20):
        times, rotations, positions, morphs = sample_clip(clip, fps, self.src.index)
        n = len(times)
        q, p = self.src.fk(rotations, positions, n)
        wide = lambda v: np.broadcast_to(v, (n, v.shape[-1]))
        delta = lambda bone: qmul(q[bone], qinv(self.src.rest_q[bone]))
        world = {tb: qmul(delta(sb), wide(self.dst.rest_q[tb])) for sb, tb in SPINE}
        for s, side in (("L", "Left"), ("R", "Right")):
            for sb, tb in (("BnOmbro", "Shoulder"), ("BnBraco", "Arm"), ("BnMao", "Hand")):
                world[side + tb] = qmul(delta(sb + s), wide(self.dst.rest_q[side + tb]))
            # A origem torce o antebraço em dois ossos; o destino tem um só.
            twist = nlerp(delta(f"BnAntBraco{s}"), delta(f"BnAntBraco{s}001"), 0.5)
            world[side + "ForeArm"] = qmul(twist, wide(self.dst.rest_q[side + "ForeArm"]))
            for finger, suffixes in FINGERS.items():
                bones = [f"BnDedo1{s}{x}" for x in suffixes]
                for j in range(3):
                    a, b = bones[min(j, 1)], bones[min(j + 1, 2)]
                    name = f"{side}Hand{finger}{j + 1}"
                    align = between(
                        self.dst.rest_p[f"{side}Hand{finger}{j + 2}"] - self.dst.rest_p[name],
                        self.src.rest_p[b] - self.src.rest_p[a],
                    )
                    world[name] = qmul(
                        delta(bones[j]), qmul(wide(align), wide(self.dst.rest_q[name]))
                    )

        src_hands = {"Left": self._src_hand(q, p, "L", n), "Right": self._src_hand(q, p, "R", n)}
        self._fix_finger_contact(world, src_hands, n)
        self._place_hands(world, q, p, src_hands, n)
        return times, self._local(world, n), self._face(morphs, q, positions, n)

    def mirror(self, local, face):
        """Troca a mão esquerda pela direita, como faz um sinalizante canhoto."""
        flip = np.array([1.0, -1.0, -1.0, 1.0])
        other = lambda name: re.sub("Left|Right", lambda m: {"Left": "Right", "Right": "Left"}[m[0]], name)
        n = len(next(iter(local.values())))
        world, _ = self.dst.fk(local, {}, n)
        mirrored = {
            other(bone): qmul(qmul(world[bone], qinv(self.dst.rest_q[bone])) * flip, self.dst.rest_q[other(bone)])
            for bone in local
        }
        return self._local(mirrored, n), {other(name): values for name, values in face.items()}

    def leads_with_left(self, times, local, window) -> bool:
        """A mão esquerda faz o sinal sozinha ou se move bem mais do que a direita."""
        _, pose = self.dst.fk(local, {}, len(times))
        inside = (times >= window[0]) & (times <= window[1])
        left, right = pose["LeftHand"][inside], pose["RightHand"][inside]
        raised = [hand[:, 1].max() > HAND_AT_REST_Y for hand in (left, right)]
        if raised != [True, True]:
            return raised[0]
        path = [np.linalg.norm(np.diff(hand, axis=0), axis=1).sum() for hand in (left, right)]
        return path[0] > 1.5 * path[1]

    def _fix_finger_contact(self, world, src_hands, n):
        for side, src in src_hands.items():
            _, pose = self.dst.fk(self._local(world, n), {}, n)
            dst = self._dst_hand(pose, side)
            offset = src["Index"][2] - src["Middle"][2]
            near = np.exp(-((np.linalg.norm(offset, axis=-1, keepdims=True) / 0.022) ** 4))
            self._bend(world, side, "Index", (1,), dst["Middle"][2] + offset, near, n)

            _, pose = self.dst.fk(self._local(world, n), {}, n)
            dst = self._dst_hand(pose, side)
            goal, total = 0, 0
            for finger in ("Index", "Middle", "Ring", "Pinky"):
                for k in (1, 2):
                    offset = src["Thumb"][2] - src[finger][k]
                    w = np.exp(-((np.linalg.norm(offset, axis=-1, keepdims=True) / 0.02) ** 2))
                    goal = goal + w * (dst[finger][k] + offset)
                    total = total + w
            goal = goal / np.maximum(total, 1e-6)
            self._bend(world, side, "Thumb", (2, 1), goal, np.clip(total, 0, 1), n)

    def _place_hands(self, world, q, p, src_hands, n):
        _, pose = self.dst.fk(self._local(world, n), {}, n)
        at = np.stack([to_dst(p[sb] + rotate(q[sb], np.broadcast_to(o, (n, 3)))) for sb, o, _, _ in self.anchors], 1)
        to = np.stack([pose[tb] + rotate(world[tb], np.broadcast_to(o, (n, 3))) for _, _, tb, o in self.anchors], 1)
        shift = to - at
        flat = lambda hand: np.stack([hand["wrist"]] + [x for f in FINGERS for x in hand[f]], 1)
        clouds = {side: flat(hand) for side, hand in src_hands.items()}
        for side, other in (("Left", "Right"), ("Right", "Left")):
            cloud = clouds[side]
            d2 = np.sum((cloud[:, :, None] - at[:, None]) ** 2, -1)
            w = 1 / (d2 + 0.012**2)
            warped = cloud + np.einsum("nka,nad->nkd", w, shift) / (w.sum(-1, keepdims=True) + 4 / 0.11**2)
            hands = np.sqrt(np.sum((cloud[:, :, None] - clouds[other][:, None]) ** 2, -1)).min(-1)
            closest = np.minimum(np.sqrt(d2).min(-1), hands)
            weight = 0.02 + np.exp(-((closest / 0.035) ** 2))
            weight /= weight.sum(1, keepdims=True)
            move = np.einsum("nk,nkd->nd", weight, warped - flat(self._dst_hand(pose, side)))
            self._solve_arm(world, pose, side, pose[side + "Hand"] + move, n)

    def _solve_arm(self, world, pose, side, wrist, n):
        shoulder, elbow = pose[side + "Arm"], pose[side + "ForeArm"]
        rest = self.dst.rest_p
        upper = np.linalg.norm(rest[side + "ForeArm"] - rest[side + "Arm"])
        lower = np.linalg.norm(rest[side + "Hand"] - rest[side + "ForeArm"])
        reach = wrist - shoulder
        length = np.linalg.norm(reach, axis=1, keepdims=True)
        axis = reach / length
        length = np.clip(length, 0.06, (upper + lower) * 0.998)
        wrist = shoulder + axis * length
        pole = elbow - shoulder
        pole = normalize(pole - axis * np.sum(pole * axis, 1, keepdims=True) + np.array([0, -1e-6, 0]))
        cos = np.clip((upper**2 + length**2 - lower**2) / (2 * upper * length), -1, 1)
        bent = shoulder + axis * cos * upper + pole * np.sqrt(1 - cos**2) * upper
        world[side + "Arm"] = qmul(between(elbow - shoulder, bent - shoulder), world[side + "Arm"])
        bone = rotate(qinv(self.dst.rest_q[side + "ForeArm"][0]), (rest[side + "Hand"] - rest[side + "ForeArm"])[0])
        current = rotate(world[side + "ForeArm"], np.broadcast_to(bone, (n, 3)))
        world[side + "ForeArm"] = qmul(between(current, wrist - bent), world[side + "ForeArm"])

    def _face(self, morphs, q, positions, n):
        """Expressões do dicionário nos blendshapes ARKit do avatar (0 a 1 por quadro)."""
        zero = np.zeros(n)
        m = lambda *names: sum((morphs.get(x, zero) for x in names), zero)

        def turned(bone):
            relative = qmul(qinv(q["BnCabeca"]), q[bone])
            rest = qmul(qinv(self.src.rest_q["BnCabeca"]), self.src.rest_q[bone])
            return np.degrees(2 * np.arccos(np.clip(np.abs(np.sum(relative * rest, -1)), 0, 1)))

        def lift(bone):
            if bone not in positions:
                return zero
            local = positions[bone] - self.src.t[self.src.index[bone]]
            return rotate(self.src.rest_q["BnCabeca"], local)[:, 1] / 0.15

        channels = {"jawOpen": turned("BnMandibula") / 32, "cheekPuff": m("InflaBochecha", "BochechaInfladaEsq", "BochechaInfladaDir")}
        channels["mouthPucker"] = m("Bico") * 0.8 + m("BochechaContraida") * 0.4
        channels["mouthRollLower"] = m("LabioContraido") * 0.6
        channels["mouthRollUpper"] = m("LabioContraido") * 0.6
        for side, pt, s, corner in (("Left", "Esq", "L", "esq"), ("Right", "Dir", "R", "dir")):
            brow = lift(f"BnSobrancLateral{s}")
            up = m(f"LevantaSobrancelha{pt}", f"Sobrancelha{pt}Aberta") + np.maximum(brow, 0)
            channels[f"browOuterUp{side}"] = up * 0.9
            channels[f"browDown{side}"] = m(f"Sobrancelha{pt}Raiva", f"BaixaSobrancelha{pt}", "FranzirSobrancelha") * 0.8 + np.maximum(-brow, 0) * 0.6
            channels[f"mouthSmile{side}"] = np.maximum(m("Sorriso") - 0.27, 0)
            channels[f"mouthFrown{side}"] = m("BaixaCantoBoca", f"baixaBocaCanto_{corner}") * 0.8
            channels[f"mouthUpperUp{side}"] = m("LabioSuperior") * 0.7
            channels[f"eyeBlink{side}"] = np.clip((turned(f"BnPalpebSuper{s}") - 8) / 45, 0, 1)
        channels["browInnerUp"] = (channels["browOuterUpLeft"] + channels["browOuterUpRight"]) / 2
        return {k: np.clip(v, 0, 1) for k, v in channels.items() if v.max() > 0.04}


def sign_window(retargeter, times, local, held=None):
    """Trecho em que o sinal acontece, sem a subida e a descida das mãos."""
    fps = 1 / (times[1] - times[0])
    n = len(times)
    _, pose = retargeter.dst.fk(local, {}, n)
    hands = np.stack([pose["LeftHand"], pose["RightHand"], pose["LeftHandIndex4"], pose["RightHandIndex4"]], 1)
    speed = np.linalg.norm(np.gradient(hands, 1 / fps, axis=0), axis=-1).max(1)
    if held and held[0] < 0.1:  # marcação da letra E cobre o clipe inteiro
        held = (0.45, times[-1] - 0.5)
    if held:
        begin, end = held
        inside = (times >= begin) & (times <= end)
        still = not inside.any() or speed[inside].mean() < 0.12
        return (begin, min(end, begin + 0.34)) if still else (begin, end)

    def edge(order):
        away = np.linalg.norm(hands[order] - hands[order[0]], axis=-1).max(1)
        out = np.flatnonzero(away > 0.25)
        if not len(out):
            return order[0]
        limit = min(len(order) - 2, out[0] + int(0.4 * fps))
        for i in range(out[0], limit):
            if speed[order[i]] <= speed[order[i + 1]] and speed[order[i]] < 0.8:
                return order[i]
        return order[limit]

    begin, end = times[edge(np.arange(n))], times[edge(np.arange(n)[::-1])]
    if end - begin < 0.3:
        middle = (begin + end) / 2
        begin, end = max(0.0, middle - 0.2), min(times[-1], middle + 0.2)
    return begin, end
