"""Reproduce the watch Foley with Python 3.11 and its standard library only."""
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


def inn():
    s = Sound(.445, 1101)
    # Two thick-walled mugs touch, then settle on the wooden tray.
    for t, gain, scale in ((.027, .9, 1), (.061, .5, .884), (.165, .23, .997)):
        s.rub(t, .022, gain*.64, 680, 6200, .04)
        s.strike(t, gain, [(hz*scale, a, d) for hz, a, d in (
            (495, .48, .016), (1297, .7, .056), (1330, .28, .043),
            (2912, .37, .034), (4564, .23, .016))])
    s.strike(.141, .48, [(173, 1, .031), (311, .59, .018), (787, .28, .01)])
    s.rub(.135, .068, .43, 110, 1500, .08)
    return s.finish(-12)


def rumours():
    s = Sound(.605, 1102)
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
                source.append((breath + 1.15*(pulse-.1875)) * sin(pi*u)**1.4)
            for freq, width, gain in ((f1, 125, .9), (f2, 175, .54), (2460, 250, .25)):
                r = exp(-pi*width/RATE)
                y = prev = 0.0
                signal = []
                for i, x in enumerate(source):
                    w = tau*freq*scale*(1+.09*sin(pi*i/n+j))/RATE
                    y, prev = x + 2*r*cos(w)*y - r*r*prev, y
                    signal.append(y)
                s.mix(t, signal, gain * (.72 if j == 2 else 1))
            s.rub(t-.01, .083, .32, 2600, 5500, .28)
    return s.finish(-17)


def hire():
    s = Sound(.355, 1103)
    # Hammer and the resonating board, with one weak rebound.
    for t, gain in ((.019, 1), (.124, .21)):
        s.rub(t, .031, 1.4*gain, 410, 7800, .025)
        s.strike(t, gain, [(171, 1, .032), (288, .65, .025), (503, .51, .021),
                            (882, .29, .017), (2661, .27, .016), (5120, .17, .01)])
    s.rub(.018, .125, .62, 70, 420, .064)
    return s.finish(-10)


def prepare():
    s = Sound(.419, 1104)
    # A strap pulled through a buckle, then the tongue catches the frame.
    s.rub(.008, .223, .61, 190, 1600, .61, .65)
    for i in range(15):
        t = .027 + .011*i - .00024*i*i
        s.strike(t, .19, [(316+i*10, 1, .005), (793+i*13, .52, .003)])
    for t, gain in ((.152, .48), (.195, 1), (.221, .31)):
        s.strike(t, gain, [(468, .48, .012), (2113, .61, .016), (3928, .35, .012)])
        s.rub(t, .016, gain, 1000, 8200, .034)
    s.rub(.209, .159, .36, 110, 1040, .21)
    return s.finish(-13)


def visit():
    s = Sound(.454, 1105)
    s.rub(.008, .19, .36, 160, 1700)
    for t, gain in ((.037, .57), (.076, .75), (.088, .51), (.14, 1),
                    (.171, .48), (.217, .29), (.238, .21)):
        f = s.rng.choice((2163, 2971, 3614)) * s.rng.uniform(.98, 1.02)
        s.strike(t, gain, [(611, .24, .008), (f, .8, .024), (f*1.058, .52, .017),
                            (f*2.15, .41, .011)])
        s.rub(t, .011, .88*gain, 2000, 10500, .059)
    return s.finish(-14)


def pour(s, start, duration, count, level):
    # Sparse grains striking a hard surface, denser in the middle.
    for _ in range(count):
        u = s.rng.random()
        t = start + duration*u
        freq = s.rng.uniform(1870, 8640)
        s.strike(t, level*sin(pi*u)*s.rng.random()**2, [(freq, 1, .00052)])


def pass_watch():
    s = Sound(.525, 1106)
    s.rub(.008, .169, .36, 310, 2370, .33)
    s.rub(.026, .46, .72, 1960, 8430, .34, .12)
    pour(s, .011, .446, 1450, .42)
    return s.finish(-17)


def wipe():
    s = Sound(.275, 1107)
    s.rub(.004, .226, 1, 170, 1090, .46, .18)
    s.rub(.038, .206, .4, 750, 2800, .48, .22)
    return s.finish(-22)


def write():
    s = Sound(.362, 1108)
    for t, d, g in ((.006, .094, 1), (.097, .063, .72), (.177, .106, .86), (.278, .042, .53)):
        s.rub(t, d, g, 810, 4310, .31, .75)
        s.rub(t, d*.72, g*.47, 275, 660, .15)
        pour(s, t, d, frames(d)//13, g*.56)
        s.strike(t, .41*g, [(947, 1, .005), (2510, .48, .008)])
    return s.finish(-21)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, help='Write into a fresh directory instead of verifying adjacent WAVs')
    args = parser.parse_args()
    if args.output:
        args.output.mkdir(parents=True)
    for effect in (inn, rumours, hire, prepare, visit, pass_watch, wipe, write):
        name = 'pass.wav' if effect is pass_watch else effect.__name__ + '.wav'
        data = effect()
        if args.output:
            (args.output / name).write_bytes(data)
        elif Path(__file__).with_name(name).read_bytes() != data:
            raise SystemExit(f'{name} differs from the render')
        print(hashlib.sha256(data).hexdigest(), name)
