import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { catchError, of } from 'rxjs';
import { Api } from '../../core/api';
import { CookieConsent } from '../../core/cookie-consent';
import { TranslatePipe } from '../../core/i18n';
import { PublicSite } from '../../core/models';
import { LanguageSwitcher } from '../../shared/language-switcher';

// The public website (10.1): company information, the pages, the registration footer and the cookie banner.
@Component({
  selector: 'app-site-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslatePipe, LanguageSwitcher],
  styles: `
    :host { display: block; min-height: 100vh; background: #f6f7f9; color: #1d2733; }
    .skip { position: absolute; left: -999px; top: 0; background: #fff; padding: .5rem 1rem; z-index: 10; }
    .skip:focus { left: .5rem; top: .5rem; }
    header.top { background: #fff; border-bottom: 1px solid #d9dee5; }
    .bar { max-width: 960px; margin: 0 auto; padding: .75rem 1rem; display: flex; flex-wrap: wrap; gap: .75rem 1.5rem; align-items: center; justify-content: space-between; }
    .brand { font-weight: 700; font-size: 1.15rem; color: #12355b; text-decoration: none; }
    nav.main { display: flex; flex-wrap: wrap; gap: .25rem .9rem; align-items: center; }
    nav.main a { color: #12355b; text-decoration: none; padding: .35rem 0; border-bottom: 2px solid transparent; }
    nav.main a.active, nav.main a:hover { border-bottom-color: #12355b; }
    a:focus-visible, button:focus-visible { outline: 3px solid #1a73e8; outline-offset: 2px; }
    .banner { text-align: center; padding: .6rem 1rem; font-size: .95rem; }
    .banner.warn { background: #fff4d6; color: #5c4400; }
    .banner.hold { background: #e8eef7; color: #12355b; }
    main { max-width: 960px; margin: 0 auto; padding: 1.5rem 1rem 3rem; }
    footer { background: #12355b; color: #e8eef7; }
    footer .bar { align-items: flex-start; }
    footer a { color: #fff; }
    footer p { margin: .2rem 0; }
    .cookies { position: fixed; left: 0; right: 0; bottom: 0; background: #fff; border-top: 2px solid #12355b; padding: .9rem 1rem; z-index: 20; box-shadow: 0 -4px 12px rgba(0,0,0,.12); }
    .cookies .inner { max-width: 960px; margin: 0 auto; display: flex; flex-wrap: wrap; gap: .75rem 1rem; align-items: center; justify-content: space-between; }
    .cookies p { margin: 0; flex: 1 1 320px; }
    .actions { display: flex; gap: .5rem; flex-wrap: wrap; }
    .btn { font: inherit; padding: .6rem 1.1rem; border-radius: 6px; border: 2px solid #12355b; background: #fff; color: #12355b; cursor: pointer; min-height: 44px; }
    .btn.primary { background: #12355b; color: #fff; }
  `,
  template: `
    <a class="skip" href="#content">{{ 'site.skip' | t }}</a>
    <header class="top">
      <div class="bar">
        <a class="brand" routerLink="/site">{{ site()?.companyName || 'CyFin' }}</a>
        <nav class="main" [attr.aria-label]="'site.mainNav' | t">
          @for (p of links(); track p.slug) {
            <a [routerLink]="p.slug === 'home' ? '/site' : ['/site', p.slug]" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">{{ p.title }}</a>
          }
          <a routerLink="/login">{{ 'site.signIn' | t }}</a>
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
            <p><strong>{{ s.companyName }}</strong></p>
            <p>{{ s.registeredAddress }}</p>
            <p>{{ s.email }} &middot; {{ s.phone }}</p>
          </div>
          <div>
            @if (s.isRegistered && s.registrationNumber) {
              <p>{{ 'site.registered' | t }} <strong>{{ s.registrationNumber }}</strong>.</p>
            } @else {
              <p>{{ 'site.registrationStatus' | t }} <strong>{{ s.registrationStatus === 'NotApplied' ? ('site.notRegistered' | t) : s.registrationStatus }}</strong>.</p>
            }
            <p>
              <a routerLink="/site/terms">{{ 'site.terms' | t }}</a> &middot; <a routerLink="/site/privacy">{{ 'site.privacy' | t }}</a> &middot;
              <a routerLink="/site/contact-and-complaints">{{ 'site.contact' | t }}</a> &middot;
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
