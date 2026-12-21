import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { catchError, of } from 'rxjs';
import { Api } from '../../core/api';
import { CookieConsent } from '../../core/cookie-consent';
import { TranslatePipe } from '../../core/i18n';
import { PublicSite } from '../../core/models';
import { LanguageSwitcher } from '../../shared/language-switcher';
import { LogoMark } from './site-art';

// The public website (10.1): company information, the pages, the registration footer and the cookie banner.
// The colours are set once here as CSS variables, so the pages inside (and the sign-up and recovery forms) share one look.
@Component({
  selector: 'app-site-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslatePipe, LanguageSwitcher, LogoMark],
  styles: `
    :host {
      --navy: #12355b;
      --navy-deep: #0d2a4a;
      --blue: #1d5fa8;
      --mint: #14967f;
      --mint-soft: #e3f6f1;
      --sky: #eaf2fb;
      --ink: #1d2733;
      --muted: #4a5565;
      --line: #dbe3ee;
      --radius: 16px;
      --shadow: 0 1px 2px rgba(18, 53, 91, .06), 0 8px 24px rgba(18, 53, 91, .08);
      display: flex; flex-direction: column; min-height: 100vh; color: var(--ink); font-size: 16px;
      background: linear-gradient(180deg, #f4f8fd 0, #f8fafc 420px);
      font-family: 'Segoe UI', system-ui, -apple-system, Roboto, 'Helvetica Neue', Arial, sans-serif;
    }
    .skip { position: absolute; left: -999px; top: 0; background: #fff; padding: .5rem 1rem; z-index: 50; border-radius: 0 0 8px 8px; }
    .skip:focus { left: .5rem; top: 0; }
    a:focus-visible, button:focus-visible, summary:focus-visible { outline: 3px solid #1a73e8; outline-offset: 2px; }

    header.top { position: sticky; top: 0; z-index: 30; background: rgba(255, 255, 255, .92); backdrop-filter: saturate(1.4) blur(10px); border-bottom: 1px solid var(--line); }
    .bar { max-width: 1120px; margin: 0 auto; padding: .65rem 1.25rem; display: flex; flex-wrap: wrap; gap: .6rem 1.5rem; align-items: center; justify-content: space-between; }
    .brand { display: inline-flex; align-items: center; gap: .6rem; font-weight: 700; font-size: 1.2rem; color: var(--navy); text-decoration: none; letter-spacing: -.01em; }
    nav.main { display: flex; flex-wrap: wrap; gap: .25rem .35rem; align-items: center; }
    nav.main a { color: var(--navy); text-decoration: none; padding: .5rem .85rem; border-radius: 999px; min-height: 44px; box-sizing: border-box; display: inline-flex; align-items: center; font-weight: 500; transition: background .15s; }
    nav.main a:hover { background: var(--sky); }
    nav.main a.active { background: var(--navy); color: #fff; }
    nav.main a.signin { border: 2px solid var(--navy); font-weight: 600; margin-left: .35rem; }
    nav.main a.signin:hover { background: var(--navy); color: #fff; }

    .banner { text-align: center; padding: .6rem 1rem; font-size: .95rem; }
    .banner.warn { background: #fff4d6; color: #5c4400; }
    .banner.hold { background: #e8eef7; color: var(--navy); }

    main { flex: 1 0 auto; width: 100%; max-width: 1120px; margin: 0 auto; padding: 1.5rem 1.25rem 3.5rem; box-sizing: border-box; }
    main:focus { outline: none; }

    footer { background: linear-gradient(160deg, var(--navy) 0, var(--navy-deep) 100%); color: #dbe6f3; margin-top: 2rem; }
    footer .bar { padding: 2.2rem 1.25rem; align-items: flex-start; gap: 1.5rem 3rem; }
    footer .brand { color: #fff; margin-bottom: .6rem; }
    footer a { color: #fff; text-underline-offset: 3px; }
    footer p { margin: .25rem 0; line-height: 1.55; }
    footer .links { display: flex; flex-wrap: wrap; gap: .3rem 1.1rem; margin-top: .75rem; }

    .cookies { position: fixed; left: .75rem; right: .75rem; bottom: .75rem; background: #fff; border: 1px solid var(--line); border-radius: var(--radius); padding: 1rem 1.25rem; z-index: 40; box-shadow: 0 12px 40px rgba(13, 42, 74, .28); }
    .cookies .inner { max-width: 1040px; margin: 0 auto; display: flex; flex-wrap: wrap; gap: .75rem 1.25rem; align-items: center; justify-content: space-between; }
    .cookies p { margin: 0; flex: 1 1 320px; line-height: 1.5; }
    .cookies a { color: var(--blue); }
    .actions { display: flex; gap: .5rem; flex-wrap: wrap; }
    .btn { font: inherit; font-weight: 600; padding: .6rem 1.2rem; border-radius: 999px; border: 2px solid var(--navy); background: #fff; color: var(--navy); cursor: pointer; min-height: 44px; }
    .btn:hover { background: var(--sky); }
    .btn.primary { background: var(--navy); color: #fff; }
    .btn.primary:hover { background: var(--blue); border-color: var(--blue); }

    @media (max-width: 640px) {
      header.top { position: static; }
      .bar { padding: .6rem .9rem; }
      main { padding-top: 1rem; }
    }
  `,
  template: `
    <a class="skip" href="#content">{{ 'site.skip' | t }}</a>
    <header class="top">
      <div class="bar">
        <a class="brand" routerLink="/site"><app-logo-mark />{{ site()?.companyName || 'CyFin' }}</a>
        <nav class="main" [attr.aria-label]="'site.mainNav' | t">
          @for (p of links(); track p.slug) {
            <a [routerLink]="p.slug === 'home' ? '/site' : ['/site', p.slug]" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">{{ p.slug === 'home' ? ('site.home' | t) : p.title }}</a>
          }
          <a class="signin" routerLink="/login">{{ 'site.signIn' | t }}</a>
          <app-language-switcher />
        </nav>
      </div>
    </header>

    @if (site(); as s) {
      @if (s.holding) { <div class="banner hold" role="status">{{ s.holdingMessage }}</div> }
      @else if (s.isTest) { <div class="banner warn" role="status">{{ 'site.testMode' | t }}</div> }
    }

    <main id="content" tabindex="-1"><router-outlet /></main>

    <footer>
      <div class="bar">
        @if (site(); as s) {
          <div>
            <div class="brand"><app-logo-mark />{{ s.companyName || 'CyFin' }}</div>
            @if (s.registeredAddress) { <p>{{ s.registeredAddress }}</p> }
            @if (s.email || s.phone) { <p>{{ s.email }}@if (s.email && s.phone) { &middot; }{{ s.phone }}</p> }
          </div>
          <div>
            @if (s.isRegistered && s.registrationNumber) {
              <p>{{ 'site.registered' | t }} <strong>{{ s.registrationNumber }}</strong>.</p>
            } @else {
              <p>{{ 'site.registrationStatus' | t }} <strong>{{ s.registrationStatus === 'NotApplied' ? ('site.notRegistered' | t) : s.registrationStatus }}</strong>.</p>
            }
            <p class="links">
              <a routerLink="/site/terms">{{ 'site.terms' | t }}</a>
              <a routerLink="/site/privacy">{{ 'site.privacy' | t }}</a>
              <a routerLink="/site/contact-and-complaints">{{ 'site.contact' | t }}</a>
              <a href="#" (click)="changeCookies($event)">{{ 'site.cookieChoices' | t }}</a>
            </p>
          </div>
        } @else {
          <p>{{ 'site.loading' | t }}</p>
        }
      </div>
    </footer>

    @if (consent.choice() === null) {
      <div class="cookies" role="dialog" aria-modal="false" aria-labelledby="cookie-title">
        <div class="inner">
          <p id="cookie-title">{{ 'site.cookieText' | t }}
            <a routerLink="/site/privacy">{{ 'site.cookieRead' | t }}</a>.</p>
          <div class="actions">
            <button class="btn" type="button" (click)="consent.decline()">{{ 'site.cookieNecessary' | t }}</button>
            <button class="btn primary" type="button" (click)="consent.accept()">{{ 'site.cookieAll' | t }}</button>
          </div>
        </div>
      </div>
    }
  `,
})
export class SiteLayout {
  protected readonly consent = inject(CookieConsent);
  protected readonly site = toSignal(inject(Api).getJson<PublicSite>('public/site').pipe(catchError(() => of(null))), { initialValue: null });

  protected links(): { slug: string; title: string }[] {
    return (this.site()?.pages ?? []).filter((p) => !['terms', 'privacy'].includes(p.slug));
  }

  protected changeCookies(event: Event): void {
    event.preventDefault();
    this.consent.reset();
  }
}
