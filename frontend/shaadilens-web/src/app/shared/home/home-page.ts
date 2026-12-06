import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { GuestSession } from '../../core/guest/guest-session';

/**
 * The site's front door ("/"): what ShaadiLens is, and the way in for the photographer.
 * It never opens a gallery by itself — a guest who opened a link in this browser gets a button back to it instead.
 * (Guests reach their gallery through their own link / QR code; an installed guest app is redirected in app.routes.)
 */
@Component({
  selector: 'app-home-page',
  imports: [MatButtonModule, MatIconModule, RouterLink],
  template: `
    <main class="home">
      <mat-icon class="logo">photo_camera</mat-icon>
      <h1>ShaadiLens</h1>
      <p class="pitch">Self-hosted wedding photo sharing: guests take a selfie and instantly see every photo they’re in.</p>

      <ul class="features">
        <li><mat-icon>face</mat-icon> Face search from one selfie (on your own server)</li>
        <li><mat-icon>qr_code_2</mat-icon> QR links for guests, the whole gallery, or the couple’s album picks</li>
        <li><mat-icon>auto_awesome</mat-icon> Culling (blurry, eyes closed, duplicates), highlights and per-guest video reels</li>
        <li><mat-icon>upload</mat-icon> Resumable uploads and a live slideshow for the venue screen</li>
      </ul>

      <div class="actions">
        <a mat-flat-button routerLink="/admin/login"><mat-icon>login</mat-icon> Photographer sign in</a>
        @if (lastLink) {
          <a mat-stroked-button [routerLink]="['/g', lastLink]"><mat-icon>photo_library</mat-icon> Back to your photos</a>
        }
      </div>
      <p class="hint">Here for the live demo? The sign-in details are in the project’s README.</p>
    </main>
  `,
  styles: `
    .home { max-width: 640px; margin: 0 auto; padding: 56px 20px 40px; text-align: center; }
    .logo { font-size: 48px; width: 48px; height: 48px; color: var(--mat-sys-primary); }
    h1 { font: var(--mat-sys-display-small); margin: 8px 0; }
    .pitch { font: var(--mat-sys-title-medium); color: var(--mat-sys-on-surface-variant); margin: 0 0 24px; }
    .features { list-style: none; padding: 0; margin: 0 auto 28px; display: grid; gap: 10px; text-align: left; max-width: 520px; }
    .features li { display: flex; gap: 10px; align-items: center; }
    .features mat-icon { color: var(--mat-sys-primary); flex: none; }
    .actions { display: flex; flex-wrap: wrap; gap: 12px; justify-content: center; }
    .hint { margin-top: 20px; font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); }
  `,
})
export class HomePage {
  protected readonly lastLink = inject(GuestSession).lastLink();
}
