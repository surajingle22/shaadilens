import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { GuestSession } from './core/guest/guest-session';

/** Started from the home screen (installed PWA), not a normal browser tab. */
function isInstalledApp(): boolean {
  return typeof window !== 'undefined' &&
    (window.matchMedia?.('(display-mode: standalone)').matches || (navigator as { standalone?: boolean }).standalone === true);
}

/**
 * Top-level routes. Each area is lazy-loaded so guests on mobile data never
 * download the admin bundle.
 *   /            landing page
 *   /admin/...   photographer / couple (JWT login in Phase 1)
 *   /g/:token    guest share link (QR code target)
 */
export const routes: Routes = [
  // "/" is the landing page and never opens a gallery by itself: the last link opened in a browser could be a
  // private one (e.g. on the owner's own laptop). Only a guest who INSTALLED the app (home-screen PWA starts at
  // "/") goes straight back to their gallery.
  {
    path: '',
    pathMatch: 'full',
    canActivate: [() => {
      const link = isInstalledApp() ? inject(GuestSession).lastLink() : null;
      return link ? inject(Router).createUrlTree(['/g', link]) : true;
    }],
    loadComponent: () => import('./shared/home/home-page').then((m) => m.HomePage),
  },
  { path: 'admin', loadChildren: () => import('./admin/admin.routes').then((m) => m.ADMIN_ROUTES) },
  { path: 'g', loadChildren: () => import('./guest/guest.routes').then((m) => m.GUEST_ROUTES) },
  // /tv/:token — fullscreen slideshow for the venue screen (Full gallery link)
  { path: 'tv/:token', loadComponent: () => import('./tv/tv-page').then((m) => m.TvPage) },
  { path: '**', loadComponent: () => import('./shared/not-found/not-found').then((m) => m.NotFound) },
];
