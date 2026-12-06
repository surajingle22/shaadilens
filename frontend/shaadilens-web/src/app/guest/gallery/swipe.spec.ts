import { decideRelease } from './swipe';

const base = { width: 400, index: 3, count: 10, velocity: 0 };

describe('decideRelease (photo viewer swipe)', () => {
  it('a slow drag past ~a fifth of the screen changes photo', () => {
    expect(decideRelease({ ...base, dx: -100 })).toBe(1); // dragged left → next
    expect(decideRelease({ ...base, dx: 100 })).toBe(-1); // dragged right → previous
  });

  it('a short slow drag springs back', () => {
    expect(decideRelease({ ...base, dx: -60 })).toBe(0);
  });

  it('a quick flick changes photo even when short', () => {
    expect(decideRelease({ ...base, dx: -40, velocity: -0.8 })).toBe(1);
    expect(decideRelease({ ...base, dx: 40, velocity: 0.8 })).toBe(-1);
  });

  it('a tiny twitch is not a flick', () => {
    expect(decideRelease({ ...base, dx: -10, velocity: -2 })).toBe(0);
  });

  it('flicking back against the drag stays on the photo', () => {
    expect(decideRelease({ ...base, dx: 60, velocity: -0.8 })).toBe(0);
  });

  it('never goes past the first or last photo', () => {
    expect(decideRelease({ ...base, index: 0, dx: 200 })).toBe(0);
    expect(decideRelease({ ...base, index: 9, dx: -200 })).toBe(0);
  });
});
