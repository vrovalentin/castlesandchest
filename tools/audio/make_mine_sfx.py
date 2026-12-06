"""Quiet, tuned mine chimes. Standard-library Python; 44.1 kHz mono PCM.

Usage: python make_mine_sfx.py <output folder>
Keep Unity's AudioImporter normalization disabled to preserve these levels.
"""
import math
import os
import struct
import sys
import wave

SR = 44100


def bell(freq, seconds, decay, attack=0.012):
    result = []
    for i in range(round(SR * seconds)):
        t = i / SR
        onset = math.sin(min(1, t / attack) * math.pi / 2) ** 2
        fade = min(1, (seconds - t) / 0.035)
        # Tuned partials instead of the old piercing, inharmonic glass overtones.
        value = sum(weight * math.sin(2 * math.pi * freq * ratio * t)
                    * math.exp(-decay * speed * t)
                    for ratio, weight, speed in ((1, 1, 1), (2, 0.18, 1.6), (3, 0.035, 2.4)))
        result.append(onset * fade * value)
    return result


def write_mine_sounds(out):
    os.makedirs(out, exist_ok=True)
    tap = bell(880, 0.38, 11)
    landing = bell(659.255, 0.55, 8)
    harmony = bell(783.991, 0.44, 9)
    offset = round(0.065 * SR)
    for i, value in enumerate(harmony):
        landing[i + offset] += 0.38 * value
    for name, samples, peak in (("pop", tap, 0.20), ("chest", landing, 0.23),
                                ("bonk", bell(783.991, 0.22, 18), 0.10)):
        scale = peak / max(abs(v) for v in samples)
        pcm = struct.pack("<" + "h" * len(samples), *(round(v * scale * 32767) for v in samples))
        with wave.open(os.path.join(out, name + ".wav"), "wb") as audio:
            audio.setparams((1, 2, SR, 0, "NONE", "not compressed"))
            audio.writeframes(pcm)
        rms = math.sqrt(sum((v * scale) ** 2 for v in samples) / len(samples))
        print(f"{name}: peak={peak:.2f}, RMS={rms:.3f}, duration={len(samples) / SR:.2f}s")


if __name__ == "__main__":
    write_mine_sounds(sys.argv[1])
