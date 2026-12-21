"""Rebuild the original mono masters. Python 3 + NumPy. No sample library."""
from pathlib import Path
import numpy as np
import wave

out = Path(__file__).resolve().parents[1] / "Assets/Combat/Resources/AlphaAudio"
out.mkdir(exist_ok=True)
sr = 44100
rng = np.random.default_rng(41173)
def render(key, duration, heavy=False):
    n = round(sr * duration)
    t = np.arange(n) / sr
    def wavelet(x):
        return np.sin(2*np.pi*x)
    def bed(low, high):
        f = np.fft.rfftfreq(n, 1/sr)
        shape = (1 + (f/high)**6)**-.5 * (1+(low/(f+1))**6)**-.5
        a = np.fft.irfft(np.fft.rfft(rng.normal(size=n))*shape, n)
        return a / np.std(a)
    def env(d, delay=0, rise=.002):
        a = np.maximum(0,t-delay)
        return -np.expm1(-a/rise)*np.exp(-a/d)
    def shock(at, weight, hz, tail):
        x = np.maximum(0,t-at)
        sub = wavelet(x*hz+2.7*(1-np.exp(-53*x)))
        return weight*((sub+.54*bed(30,120))*env(tail,at,.005)
            + .63*bed(140,650)*env(tail*.54,at)
            + .72*bed(850,7600)*env(.028,at,.0005))
    def ring(hz, d, start=0):
        return wavelet(t*hz)*env(d,start)
    if key == 1: # propellant, recoil, counter-recoil and breech
        s = shock(.002,1,39 if heavy else 65,.55 if heavy else .24)
        s += shock(.061,.48,51,.23)+.28*bed(900,6000)*env(.046,.18)
        for f in [188,291,467,823]:
            s += .13*ring(f,.19,.043)
        if heavy:
            s += shock(.23,.72,36,.48)+shock(.51,.28,47,.34)
    elif key == 0:
        s = (wavelet(t*87+450*t*t)+.56*wavelet(t*181+685*t*t))*env(.27,0,.098)
        s += shock(.128,.87,53,.28)+.67*wavelet(158*t+.29*wavelet(91*t))*env(.23,.13)
        if heavy:
            s += shock(.145,1.1,34,.64)+.52*ring(61,.48,.156)
            s += .39*wavelet(75*t+5*wavelet(22*t))*env(.74,.162)
    elif key in [2,3]:
        s = .48*bed(62,350)*env(.45,0,.04)+.24*bed(1000,6200)*env(.19)
        s += .35*wavelet(240*t+88*t*t)*env(.31)+shock(.008,.67,51,.18)
        if key == 3:
            s += .45*ring(47,.65)+.38*bed(38,120)*env(.62)
    elif key == 4:
        s = .5*bed(1300,8100)*env(.029)+.39*bed(95,780)*env(.09)
        s += wavelet(612*t-208*t*t+.36*wavelet(1240*t))*env(.061)
        s += .56*ring(119,.104)+.23*ring(1769,.12,.021)
    elif key == 5:
        s = .45*bed(88,305)*env(.21)+.53*ring(72,.22)
        for at in [0,.013,.046,.057,.121,.212]:
            s += bed(1450,9000)*env(.008,at,.0003)*np.exp(-at*7)
        s += .32*wavelet(385*t+.25*wavelet(61*t))*env(.18,.014)
    elif key == 6:
        s = shock(.002,.93,61,.19)
        for i in range(10):
            s += .19*ring(rng.uniform(325,2310),rng.uniform(.043,.22),rng.uniform(0,.026))
    elif key in [7,8,19,21]:
        s = shock(0,.85,43,.34)
        for at in [.024,.089,.165,.31]:
            s += shock(at,rng.uniform(.19,.52),rng.uniform(38,68),.3)
        if key == 19:
            s += shock(.15,1.22,32,.7)+.63*wavelet(88*t+7*(1-np.exp(-11*t)))*env(.68)
        if key == 8:
            s += shock(.14,1.26,36,.6)+.28*bed(50,280)*env(.64,.22)
        if key == 21:
            for at in [.24,.49,.59,.87,1.19]:
                s += shock(at,.64,51,.23)
            s += .14*bed(840,4900)*env(.74)
    elif key in [9,10,11]:
        hz = [460,520,253][key-9]
        s = .27*bed(930,4200)*env(.006)+.42*ring(hz,.024)+.2*ring(hz*1.52,.022)
        if key != 10:
            s += .27*ring(hz*.75,.04,.055)
    elif key == 12: # circular noise and integer pitch periods
        s = .58*wavelet(49*t)+.36*wavelet(98*t)+.21*wavelet(153*t)
        s += .37*bed(44,175)+.12*bed(255,1520)+.03*bed(1400,5400)
    elif key == 20:
        s = wavelet(314*t+.22*wavelet(96*t))+.37*wavelet(628*t)+.19*bed(510,1530)
    else:
        s = .32*bed(140,1450)*env(.24)+.62*wavelet((180 if key==18 else 465)*t+(250 if key==18 else -213)*t*t)*env(.18)
    if key not in [12,20]:
        direct = s.copy()
        for d in [.026,.047,.097,.149,.213]:
            k = round(d*sr)
            if k<n:
                s[k:] += direct[:-k]*.19*np.exp(-7*d)
        s *= np.minimum(1,t/.0007)*np.minimum(1,(duration-t)/.043)
    s -= np.mean(s)
    s = np.tanh(s/np.max(abs(s))*2.4)*.84
    stem = str(key)+('XL' if heavy else '')
    with wave.open(str(out/(stem+'.wav')), 'wb') as file:
        file.setparams((1,2,sr,n,'NONE',''))
        file.writeframes(np.rint(s*32767).astype('<i2').tobytes())
    print(stem, duration, 'peak', round(max(abs(s)),4), 'rms',round(np.sqrt(np.mean(s*s)),4))

for key,duration in enumerate([1.23,1.32,1.52,1.94,.58,.82,.85,1.95,3,.18,.1,.23,3,0,0,0,0,.79,.79,3.15,2,1.98]):
    if duration:
        render(key, duration)
render(1,2.77,True)

render(0,2.52,True)
