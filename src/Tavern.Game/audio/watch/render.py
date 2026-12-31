"""Reproduce the two synthesized watch effects with Python 3.11 and its standard library only."""
import argparse
import hashlib
import io
import random
import struct
import wave
from math import cos, exp, pi, sin, tau
from pathlib import Path

RATE = 44100


def frames(seconds):
    return round(RATE * seconds)


class Sound:
    def __init__(self, duration, seed):
        self.x = [0.0] * frames(duration)
        self.rng = random.Random(seed)

    def mix(self, start, samples, gain):
        # Gain specifies the peak of this layer before room reflections.
        scale = gain / max(map(abs, samples))
        offset = frames(start)
        for i, x in enumerate(samples[:len(self.x) - offset]):
            self.x[offset + i] += x * scale

    def strike(self, start, gain, modes):
        """Decaying, inharmonic modes of a struck object, with a soft attack."""
        for hz, weight, decay in modes:
            n = min(len(self.x) - frames(start), frames(decay * 7))
            w = tau * hz / RATE
            self.mix(start, [sin(w*i) * min(1, i/14) * exp(-i/(RATE*decay))
                             for i in range(n)], gain * weight)

    def rub(self, start, duration, gain, low, high, attack=0.25, roughness=0.3):
        """A shaped band of friction noise with uneven contact pressure."""
        signal = []
        slow = fast = pressure = 0.0
        a, b = [1 - exp(-tau*f/RATE) for f in (low, high)]
        n = frames(duration)
        for i in range(n):
            sample = self.rng.uniform(-1, 1)
            slow += a * (sample - slow)
            fast += b * (sample - fast)
            pressure = .985*pressure + .015*self.rng.uniform(-1, 1)
            t = i / n
            envelope = sin(pi/2 * min(t/attack, (1-t)/(1-attack))) ** 2
            signal.append((fast-slow) * envelope * max(0, 1 + roughness*18*pressure))
        self.mix(start, signal, gain)

    def finish(self, peak_db):
        # Early reflections, with less treble than the direct sound.
        dry = self.x.copy()
        for delay, gain in ((.0097, .14), (.0158, -.09), (.0244, .08), (.037, .04)):
            y = 0
            offset = frames(delay)
            for i, x in enumerate(dry[:-offset]):
                y += .32 * (x-y)
                self.x[i+offset] += y * gain

        # Remove rumble, roll off the top octave and feather both edges.
        low = high = 0
        for i, x in enumerate(self.x):
            low += .009 * (x-low)
            high += .67 * (x-low-high)
            self.x[i] = high * min(1, i/44, (len(self.x)-1-i)/880)
        scale = 32767 * 10**(peak_db/20) / max(map(abs, self.x))
        pcm = [round(x*scale) for x in self.x]
        buf = io.BytesIO()
        with wave.open(buf, 'wb') as out:
            out.setparams((1, 2, RATE, 0, 'NONE', ''))
            out.writeframes(struct.pack(f'<{len(pcm)}h', *pcm))
        return buf.getvalue()


def rumours():
    s = Sound(.44, 1102)
    # Two overlapping breaths. Move the resonances between vowel shapes
    # without using words, recorded voices or a speech model.
    for start, pitch, scale in ((.011, 119, 1), (.082, 183, 1.16)):
        for j in range(3):
            t = start + j*.133 + s.rng.uniform(0, .021)
            n = frames(s.rng.uniform(.135, .20))
            f1, f2 = s.rng.choice([(430, 1070), (540, 1510), (305, 1840), (330, 930)])
            phase = s.rng.random()
            source = []
            for i in range(n):
                u = i/n
                phase += pitch * (1.055-.11*u+.022*sin(9*u+j))/RATE
                breath = s.rng.uniform(-1, 1)
                pulse = max(0, sin(tau*phase))**4
                source.append((breath + .45*(pulse-.1875)) * sin(pi*u)**1.4)
            for freq, width, gain in ((f1, 154, .62), (f2, 210, .49), (2460, 250, .29)):
                r = exp(-pi*width/RATE)
                y = prev = 0.0
                signal = []
                for i, x in enumerate(source):
                    w = tau*freq*scale*(1+.09*sin(pi*i/n+j))/RATE
                    y, prev = x + 2*r*cos(w)*y - r*r*prev, y
                    signal.append(y)
                s.mix(t, signal, gain * (.72 if j == 2 else 1))
            s.rub(t-.01, .083, .56, 2600, 5500, .28)
    # Fade the final breath before the board wipe.
    tail = frames(.045)
    for i in range(tail):
        s.x[-1-i] *= sin(i / tail * pi / 2)**2
    return s.finish(-19)


def hire():
    s = Sound(.355, 1103)
    # Hammer and the resonating board, with one weak rebound.
    for t, gain in ((.019, 1), (.124, .21)):
        s.rub(t, .031, 1.4*gain, 410, 7800, .025)
        s.strike(t, gain, [(171, 1, .032), (288, .65, .025), (503, .51, .021),
                            (882, .29, .017), (2661, .27, .016), (5120, .17, .01)])
    s.rub(.018, .125, .62, 70, 420, .064)
    return s.finish(-10)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, help='Write into a fresh directory instead of verifying adjacent WAVs')
    args = parser.parse_args()
    if args.output:
        args.output.mkdir(parents=True)
    for effect in (rumours, hire):
        name = effect.__name__ + '.wav'
        data = effect()
        if args.output:
            (args.output / name).write_bytes(data)
        elif Path(__file__).with_name(name).read_bytes() != data:
            raise SystemExit(f'{name} differs from the render')
        print(hashlib.sha256(data).hexdigest(), name)
