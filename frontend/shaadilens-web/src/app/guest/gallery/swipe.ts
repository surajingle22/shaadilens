/** Tuning for the photo viewer's swipe gestures (see Lightbox). */
export const SWIPE = {
  /** Finger must move this far before we decide "sideways = swipe" or "down = close". */
  lockPx: 10,
  /** Movement below this counts as a tap (double-tap = zoom). */
  tapSlopPx: 10,
  /** Fraction of the screen width a slow drag must cover to change photo. */
  distanceRatio: 0.22,
  /** A flick faster than this (px per ms) changes photo even if it's short… */
  flickVelocity: 0.35,
  /** …but it must still move at least this far (avoids accidental flicks). */
  flickMinPx: 24,
  /** Drag past the first/last photo moves at this fraction of the finger (rubber band). */
  edgeResistance: 0.3,
  /** Pull down further than this to close the viewer. */
  dismissPx: 110,
};

export interface Release {
  /** Horizontal distance the photo was dragged (after edge resistance); negative = towards the next photo. */
  dx: number;
  width: number;
  /** px per ms at release; negative = moving left (towards the next photo). */
  velocity: number;
  index: number;
  count: number;
}

/** Where to go when the finger lifts: +1 next photo, -1 previous, 0 back to the current one. */
export function decideRelease({ dx, width, velocity, index, count }: Release): -1 | 0 | 1 {
  const far = Math.abs(dx) > width * SWIPE.distanceRatio;
  const flick = Math.abs(velocity) > SWIPE.flickVelocity && Math.abs(dx) > SWIPE.flickMinPx;
  if (!far && !flick) return 0;
  // A flick against the drag direction (dragged right, flicked back left) means "stay".
  if (flick && !far && Math.sign(velocity) !== Math.sign(dx)) return 0;
  const delta = dx < 0 ? 1 : -1;
  const next = index + delta;
  return next < 0 || next >= count ? 0 : delta;
}
