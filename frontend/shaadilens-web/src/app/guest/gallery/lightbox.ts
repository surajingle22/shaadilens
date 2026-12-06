import { Component, DestroyRef, ElementRef, HostListener, Injector, afterNextRender, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { GuestPhoto } from '../../core/api/guest-api';
import { SWIPE, decideRelease } from './swipe';

/**
 * Full-screen photo viewer.
 *  - swipe left/right (or ←/→ keys, or the arrow buttons) to move; the photos slide like a carousel
 *  - swipe down, Esc, ✕ or the phone's Back button to close (Back closes the viewer, not the gallery)
 *  - pinch with two fingers or double-tap to zoom; drag to pan while zoomed
 * Built on Pointer Events, so it works the same for touch, mouse and pen.
 *
 * Smoothness: the previous, current and next photo are all on screen side by side (a 3-slide "track"), so a swipe
 * shows the next photo sliding in under your finger. During a drag the track is moved directly with a GPU
 * transform once per animation frame (no Angular change detection per finger move). On release it animates to
 * the next slide and only then the index changes — the same <img> elements stay, so nothing reloads or flickers.
 * `closed` carries the index of the last photo viewed, so the gallery can scroll to it.
 */
@Component({
  selector: 'app-lightbox',
  imports: [MatButtonModule, MatIconModule],
  template: `
    <div class="lightbox" role="dialog" aria-modal="true" aria-label="Photo viewer" #root>
      <header>
        <button mat-icon-button (click)="close()" aria-label="Close"><mat-icon>close</mat-icon></button>
        <span class="count">{{ index() + 1 }} / {{ photos().length }}</span>
        <span class="tools">
          @if (selectable()) {
            @if (picks().has(current().id)) {
              <button mat-icon-button (click)="editComment.emit(current())" aria-label="Comment"><mat-icon>edit_note</mat-icon></button>
            }
            <button mat-icon-button class="heart" [class.on]="picks().has(current().id)" (click)="toggleSelect.emit(current())"
                    [attr.aria-label]="picks().has(current().id) ? 'Remove from selection' : 'Add to selection'">
              <mat-icon [class.filled]="picks().has(current().id)">favorite</mat-icon>
            </button>
          }
          @if (feedback() === 'mine') {
            <button mat-button class="not-me" (click)="reject.emit(current())"><mat-icon>person_off</mat-icon> Not me</button>
          }
          @if (canDownload()) {
            <button mat-icon-button (click)="download.emit(current())" aria-label="Download"><mat-icon>download</mat-icon></button>
          }
        </span>
      </header>

      <div class="stage"
           (pointerdown)="down($event)" (pointermove)="move($event)" (pointerup)="up($event)" (pointercancel)="cancel($event)"
           (dblclick)="toggleZoom()">
        <div class="track" #track (transitionend)="settled($event)">
          @for (s of slides(); track s.photo.id) {
            <div class="slide" [style.transform]="'translate3d(' + s.pos * 100 + '%, 0, 0)'">
              <img [src]="s.photo.webUrl" alt="Photo" draggable="false" decoding="async"
                   [attr.fetchpriority]="s.pos === 0 ? 'high' : 'low'" [class.current]="s.pos === 0" />
            </div>
          }
        </div>
      </div>

      @if (index() > 0) {
        <button mat-icon-button class="nav prev" (click)="go(-1)" aria-label="Previous"><mat-icon>chevron_left</mat-icon></button>
      }
      @if (index() < photos().length - 1) {
        <button mat-icon-button class="nav next" (click)="go(1)" aria-label="Next"><mat-icon>chevron_right</mat-icon></button>
      }
      @if (selectable() && picks().get(current().id); as note) {
        <footer class="note"><mat-icon inline>sticky_note_2</mat-icon> {{ note }}</footer>
      }
      @if (feedback() === 'maybe') {
        <footer class="ask">
          <span>Is this you?</span>
          <button mat-stroked-button (click)="reject.emit(current())"><mat-icon>close</mat-icon> Not me</button>
          <button mat-flat-button (click)="confirm.emit(current())"><mat-icon>check</mat-icon> Yes, that’s me</button>
        </footer>
      }
      <ng-content />
    </div>
  `,
  styles: `
    /* touch-action + overscroll-behavior on the WHOLE viewer: a swipe on the header or footer must not scroll the
       gallery page underneath (that used to scroll it back towards the top). */
    .lightbox { position: fixed; inset: 0; z-index: 1000; background: #000; color: #fff; display: flex; flex-direction: column;
      touch-action: none; overscroll-behavior: contain; --bg: 1; background: rgb(0 0 0 / var(--bg)); }
    header { display: flex; align-items: center; justify-content: space-between; padding: 4px; position: absolute; top: 0; left: 0; right: 0; z-index: 2;
      background: linear-gradient(rgb(0 0 0 / .6), transparent); }
    header button, .nav { color: #fff; }
    .count { font: var(--mat-sys-label-large); font-variant-numeric: tabular-nums; }
    .stage { flex: 1; position: relative; overflow: hidden; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none; }
    .track { position: absolute; inset: 0; will-change: transform; transform: translate3d(0, 0, 0); }
    .track.animate { transition: transform var(--swipe-ms, 280ms) cubic-bezier(.22, .61, .36, 1); }
    .slide { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; }
    /* a small gap between photos while they slide */
    .slide img { max-width: calc(100% - 16px); max-height: 100%; object-fit: contain; transform-origin: center; }
    .slide img.current { will-change: transform; }
    .slide img.animate { transition: transform .22s ease-out; }
    .nav { position: absolute; top: 50%; translate: 0 -50%; background: rgb(0 0 0 / .35); z-index: 2; }
    .prev { left: 8px; }
    .next { right: 8px; }
    .tools { display: flex; align-items: center; gap: 4px; }
    .heart.on { color: #ff4d6d; }
    .note { position: absolute; left: 0; right: 0; bottom: 0; z-index: 2; padding: 14px 16px calc(14px + env(safe-area-inset-bottom));
      background: linear-gradient(transparent, rgb(0 0 0 / .75)); text-align: center; }
    .not-me { color: #fff; }
    .ask { position: absolute; left: 0; right: 0; bottom: 0; z-index: 2; display: flex; flex-wrap: wrap; align-items: center; justify-content: center;
      gap: 8px; padding: 16px 12px calc(16px + env(safe-area-inset-bottom)); background: linear-gradient(transparent, rgb(0 0 0 / .75)); }
    .ask span { width: 100%; text-align: center; font: var(--mat-sys-title-medium); }
    .ask button { min-width: 140px; height: 44px; border-radius: 22px; }
    .ask [mat-stroked-button] { color: #fff; border-color: rgb(255 255 255 / .6); }
    @media (pointer: coarse) { .nav { display: none; } }
    @media (prefers-reduced-motion: reduce) { .track.animate { --swipe-ms: 1ms; } .slide img.animate { transition: none; } }
  `,
})
export class Lightbox {
  readonly photos = input.required<GuestPhoto[]>();
  readonly startIndex = input(0);
  readonly canDownload = input(false);
  /** Which "is this you?" buttons to show: none (Full gallery), Not me ("Your photos"), or both ("Might be you?"). */
  readonly feedback = input<'none' | 'mine' | 'maybe'>('none');
  readonly confirm = output<GuestPhoto>();
  readonly reject = output<GuestPhoto>();
  /** Selection links: show the heart; `picks` maps picked photo ids to their comment. */
  readonly selectable = input(false);
  readonly picks = input<ReadonlyMap<string, string | null>>(new Map());
  readonly toggleSelect = output<GuestPhoto>();
  readonly editComment = output<GuestPhoto>();
  /** The viewer closed; carries the index of the last photo viewed (the gallery scrolls to it). */
  readonly closed = output<number>();
  readonly download = output<GuestPhoto>();
  /** Asks the parent to load more photos when we reach the end of what's loaded. */
  readonly nearEnd = output<void>();

  private readonly offset = signal<number | null>(null);
  protected readonly index = computed(() => Math.max(0, Math.min(this.offset() ?? this.startIndex(), this.photos().length - 1)));
  protected readonly current = computed(() => this.photos()[this.index()]);
  /** Previous, current and next photo with their slot (-1, 0, +1). Tracked by photo id, so after a swipe the
   *  same <img> just moves to the middle slot — no reload, no flash. */
  protected readonly slides = computed(() => {
    const i = this.index();
    const list = this.photos();
    return [-1, 0, 1].filter((d) => list[i + d]).map((d) => ({ photo: list[i + d], pos: d }));
  });

  private readonly injector = inject(Injector);
  private readonly root = viewChild.required<ElementRef<HTMLElement>>('root');
  private readonly track = viewChild.required<ElementRef<HTMLElement>>('track');

  // ---- gesture state (plain fields: written per pointer move, rendered once per animation frame) ----
  private readonly pointers = new Map<number, { x: number; y: number }>();
  private gesture: 'none' | 'undecided' | 'swipe' | 'dismiss' | 'pan' | 'pinch' = 'none';
  private startX = 0;
  private startY = 0;
  private startTime = 0;
  private dx = 0;
  private dy = 0;
  private samples: { x: number; t: number }[] = [];
  // zoom of the current photo
  private scale = 1;
  private panX = 0;
  private panY = 0;
  private pinchStart = { dist: 0, scale: 1, panX: 0, panY: 0 };
  private frame = 0;
  /** A slide animation is running; input is ignored until it ends (no double jumps). */
  private sliding = false;
  private pendingDelta = 0;
  private lastTap = { t: 0, x: 0, y: 0 };
  private historyEntry = false;
  private closing = false;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      // Stop the gallery page underneath from scrolling while the viewer is open. overflow:hidden on <html> keeps
      // the scroll position as it is (unlike the old `position: fixed` trick), so closing returns to the same place.
      const html = document.documentElement;
      const before = html.style.overflow;
      html.style.overflow = 'hidden';
      // Back button / back swipe closes the viewer instead of leaving the gallery: add one history entry.
      // Keep the router's state (navigationId) so Angular's router ignores our same-URL entry.
      history.pushState({ ...(history.state ?? {}), lightbox: true }, '');
      this.historyEntry = true;
      const onPop = () => {
        this.historyEntry = false;
        this.finishClose();
      };
      window.addEventListener('popstate', onPop);
      destroyRef.onDestroy(() => {
        window.removeEventListener('popstate', onPop);
        cancelAnimationFrame(this.frame);
        html.style.overflow = before;
        // Closed by the app (e.g. "Not me") rather than Back: remove our history entry again.
        if (this.historyEntry && history.state?.lightbox) history.back();
      });
    });
  }

  /** ✕ button / Esc / swipe down. Going back in history removes our entry; popstate then finishes the close. */
  protected close(): void {
    if (this.closing) return;
    this.closing = true;
    if (this.historyEntry && history.state?.lightbox) history.back();
    else this.finishClose();
  }

  private finishClose(): void {
    this.closing = true;
    this.closed.emit(this.index());
  }

  // ---------------------------------------------------------------- navigation

  /** Buttons and keys: the same slide animation as a swipe. */
  protected go(delta: number): void {
    if (this.sliding || this.gesture !== 'none') return;
    const next = this.index() + delta;
    if (next < 0 || next >= this.photos().length) return;
    this.resetZoom(false);
    this.slideTo(delta);
  }

  /** Animate the track one slide left (+1) or right (-1), or back to the middle (0). */
  private slideTo(delta: number): void {
    const track = this.track().nativeElement;
    const width = track.clientWidth || window.innerWidth;
    // Faster when the finger already brought the photo most of the way.
    const remaining = Math.abs(-delta * width - this.dx);
    const ms = Math.round(Math.min(320, Math.max(140, (remaining / width) * 320)));
    this.sliding = true;
    this.pendingDelta = delta;
    track.style.setProperty('--swipe-ms', `${ms}ms`);
    track.classList.add('animate');
    track.style.transform = `translate3d(${-delta * width}px, 0, 0)`;
    // Already there (e.g. a release exactly on target, or reduced motion): no transitionend will come.
    if (Math.abs(-delta * width - this.dx) < 1 || ms <= 1) queueMicrotask(() => this.settle());
    // Safety net if transitionend is swallowed (tab hidden mid-animation, etc.).
    setTimeout(() => this.sliding && this.settle(), ms + 120);
  }

  protected settled(e: TransitionEvent): void {
    if (e.target === this.track().nativeElement && e.propertyName === 'transform') this.settle();
  }

  /** The slide animation ended: commit the new index and put the track back to the middle without animation.
   *  Both happen in the same frame, and the <img> elements are reused (tracked by id), so there's no jump. */
  private settle(): void {
    if (!this.sliding) return;
    this.sliding = false;
    this.dx = 0;
    const delta = this.pendingDelta;
    this.pendingDelta = 0;
    const recenter = () => {
      const track = this.track().nativeElement;
      track.classList.remove('animate');
      track.style.transform = 'translate3d(0, 0, 0)';
    };
    if (!delta) {
      recenter();
      return;
    }
    const next = this.index() + delta;
    this.offset.set(next);
    // Re-center only AFTER Angular has moved the slides (new photo into the middle slot). Both happen before the
    // browser paints, so the photo you swiped to stays exactly where it is — no one-frame jump back.
    afterNextRender({ write: recenter }, { injector: this.injector });
    if (next >= this.photos().length - 3) this.nearEnd.emit();
  }

  // ---------------------------------------------------------------- zoom

  protected toggleZoom(): void {
    if (this.scale > 1) this.resetZoom(true);
    else {
      this.scale = 2.5;
      this.applyZoom(true);
    }
  }

  private resetZoom(animate: boolean): void {
    this.scale = 1;
    this.panX = 0;
    this.panY = 0;
    this.applyZoom(animate);
  }

  private currentImg(): HTMLImageElement | null {
    return this.track().nativeElement.querySelector('img.current');
  }

  private applyZoom(animate: boolean): void {
    const img = this.currentImg();
    if (!img) return;
    img.classList.toggle('animate', animate);
    img.style.transform = this.scale === 1 && this.panX === 0 && this.panY === 0
      ? ''
      : `translate3d(${this.panX}px, ${this.panY}px, 0) scale(${this.scale})`;
  }

  // ---------------------------------------------------------------- pointer gestures

  protected down(e: PointerEvent): void {
    if (this.sliding) return;
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    (e.currentTarget as HTMLElement).setPointerCapture?.(e.pointerId);
    this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });

    if (this.pointers.size === 2) {
      // Second finger: pinch-zoom, whatever the first finger was doing.
      const [a, b] = [...this.pointers.values()];
      this.gesture = 'pinch';
      this.pinchStart = { dist: Math.hypot(a.x - b.x, a.y - b.y), scale: this.scale, panX: this.panX, panY: this.panY };
      this.dx = 0;
      this.dy = 0;
      this.render();
      return;
    }
    if (this.pointers.size > 2) return;

    this.gesture = this.scale > 1 ? 'pan' : 'undecided';
    this.startX = e.clientX;
    this.startY = e.clientY;
    this.startTime = e.timeStamp;
    this.dx = 0;
    this.dy = 0;
    this.samples = [{ x: e.clientX, t: e.timeStamp }];
    this.pinchStart = { ...this.pinchStart, panX: this.panX, panY: this.panY };
    this.track().nativeElement.classList.remove('animate');
    this.currentImg()?.classList.remove('animate');
  }

  protected move(e: PointerEvent): void {
    if (!this.pointers.has(e.pointerId)) return;
    this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });

    if (this.gesture === 'pinch') {
      const pts = [...this.pointers.values()];
      if (pts.length < 2 || !this.pinchStart.dist) return;
      const dist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y);
      this.scale = Math.min(5, Math.max(1, this.pinchStart.scale * (dist / this.pinchStart.dist)));
      this.schedule();
      return;
    }

    const dx = e.clientX - this.startX;
    const dy = e.clientY - this.startY;
    if (this.gesture === 'pan') {
      this.panX = this.pinchStart.panX + dx;
      this.panY = this.pinchStart.panY + dy;
      this.schedule();
      return;
    }
    if (this.gesture === 'undecided') {
      // Lock the direction after a few pixels: sideways = change photo, downwards = close.
      if (Math.hypot(dx, dy) < SWIPE.lockPx) return;
      this.gesture = Math.abs(dx) >= Math.abs(dy) ? 'swipe' : dy > 0 ? 'dismiss' : 'none';
      if (this.gesture === 'none') return;
    }
    if (this.gesture === 'swipe') {
      const atEdge = (dx > 0 && this.index() === 0) || (dx < 0 && this.index() === this.photos().length - 1);
      this.dx = atEdge ? dx * SWIPE.edgeResistance : dx; // rubber band at the first / last photo
      this.samples.push({ x: e.clientX, t: e.timeStamp });
      if (this.samples.length > 6) this.samples.shift();
      this.schedule();
    } else if (this.gesture === 'dismiss') {
      this.dy = Math.max(0, dy);
      this.dx = dx * 0.4;
      this.schedule();
    }
  }

  protected up(e: PointerEvent): void {
    if (!this.pointers.has(e.pointerId)) return;
    this.pointers.delete(e.pointerId);
    const gesture = this.gesture;

    if (gesture === 'pinch') {
      if (this.pointers.size === 1) {
        // One finger still down after a pinch: continue as a pan from here.
        const [p] = [...this.pointers.values()];
        this.gesture = this.scale > 1 ? 'pan' : 'none';
        this.startX = p.x;
        this.startY = p.y;
        this.pinchStart = { ...this.pinchStart, panX: this.panX, panY: this.panY };
        return;
      }
      this.gesture = 'none';
      if (this.scale <= 1.05) this.resetZoom(true);
      return;
    }
    if (this.pointers.size > 0) return;
    this.gesture = 'none';

    const moved = Math.hypot(e.clientX - this.startX, e.clientY - this.startY);
    if (moved < SWIPE.tapSlopPx && e.timeStamp - this.startTime < 300) {
      this.tap(e);
      return;
    }

    if (gesture === 'pan') return;
    if (gesture === 'dismiss') {
      if (this.dy > SWIPE.dismissPx) {
        this.close();
        return;
      }
      this.dx = 0;
      this.dy = 0;
      this.springBack();
      return;
    }
    if (gesture === 'swipe') {
      const width = this.track().nativeElement.clientWidth || window.innerWidth;
      const delta = decideRelease({
        dx: this.dx,
        width,
        velocity: this.velocity(e),
        index: this.index(),
        count: this.photos().length,
      });
      this.slideTo(delta);
    }
  }

  /** Browser took the gesture away (e.g. a system swipe): put everything back. */
  protected cancel(e: PointerEvent): void {
    this.pointers.delete(e.pointerId);
    if (this.pointers.size) return;
    this.gesture = 'none';
    this.dx = 0;
    this.dy = 0;
    this.springBack();
  }

  /** Double-tap (touch) toggles zoom; mice use dblclick. */
  private tap(e: PointerEvent): void {
    if (e.pointerType === 'mouse') return;
    const now = e.timeStamp;
    if (now - this.lastTap.t < 300 && Math.hypot(e.clientX - this.lastTap.x, e.clientY - this.lastTap.y) < 30) {
      this.lastTap = { t: 0, x: 0, y: 0 };
      this.toggleZoom();
    } else {
      this.lastTap = { t: now, x: e.clientX, y: e.clientY };
    }
  }

  /** px per ms over the last ~100 ms of the drag (a quick flick counts even if it's short). */
  private velocity(e: PointerEvent): number {
    const recent = this.samples.filter((s) => e.timeStamp - s.t < 100);
    const first = recent[0] ?? this.samples[0];
    if (!first) return 0;
    const dt = e.timeStamp - first.t;
    return dt > 0 ? (e.clientX - first.x) / dt : 0;
  }

  private springBack(): void {
    const track = this.track().nativeElement;
    track.classList.add('animate');
    track.style.setProperty('--swipe-ms', '220ms');
    track.style.transform = 'translate3d(0, 0, 0)';
    this.root().nativeElement.style.setProperty('--bg', '1');
    const img = this.currentImg();
    if (img) {
      img.classList.add('animate');
      img.style.transform = '';
    }
  }

  /** One DOM write per animation frame, however many pointer events arrive. */
  private schedule(): void {
    if (this.frame) return;
    this.frame = requestAnimationFrame(() => {
      this.frame = 0;
      this.render();
    });
  }

  private render(): void {
    const track = this.track().nativeElement;
    if (this.gesture === 'dismiss') {
      // Pull the photo down; the black background fades so you can tell it will close.
      track.style.transform = 'translate3d(0, 0, 0)';
      const img = this.currentImg();
      if (img) img.style.transform = `translate3d(${this.dx}px, ${this.dy}px, 0) scale(${Math.max(0.85, 1 - this.dy / 2000)})`;
      this.root().nativeElement.style.setProperty('--bg', String(Math.max(0.4, 1 - this.dy / 500)));
      return;
    }
    if (this.gesture === 'pinch' || this.gesture === 'pan') {
      this.applyZoom(false);
      return;
    }
    track.style.transform = `translate3d(${this.dx}px, 0, 0)`;
  }

  @HostListener('document:keydown', ['$event'])
  protected key(e: KeyboardEvent): void {
    if (e.key === 'ArrowRight') this.go(1);
    else if (e.key === 'ArrowLeft') this.go(-1);
    else if (e.key === 'Escape') this.close();
  }
}
