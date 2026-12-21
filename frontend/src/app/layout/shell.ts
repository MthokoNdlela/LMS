import { Component, inject } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { catchError, filter, of } from 'rxjs';
import { Api } from '../core/api';
import { AuthService } from '../core/auth.service';
import { humanize } from '../core/format';
import { InboxState } from '../core/inbox-state';
import { I18n, TranslatePipe } from '../core/i18n';
import { LanguageSwitcher } from '../shared/language-switcher';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslatePipe, LanguageSwitcher],
  styles: `
    .count { display: inline-block; min-width: 20px; padding: 0 6px; margin-left: 6px; border-radius: 999px; background: #f5c542; color: #1f2937; font-size: .75rem; font-weight: 700; text-align: center; }
    .sidebar .lang { padding: 0 10px 12px; color: #cfd6e8; }
  `,
  template: `
    <a class="skip-link" href="#main-content">{{ 'site.skip' | t }}</a>
    <div class="shell">
      <aside class="sidebar">
        <div class="brand">CyFin</div>
        <div class="lang"><app-language-switcher /></div>
        <nav [attr.aria-label]="'shell.nav' | t">
          @if (auth.isAdmin()) {
            <a routerLink="/dashboard" routerLinkActive="active">{{ 'nav.dashboard' | t }}</a>
            <a routerLink="/customers" routerLinkActive="active">{{ 'nav.customers' | t }}</a>
            <a routerLink="/applications" routerLinkActive="active">{{ 'nav.applications' | t }}</a>
            <a routerLink="/loans" routerLinkActive="active">{{ 'nav.loans' | t }}</a>
            <a routerLink="/payouts" routerLinkActive="active">{{ 'nav.payouts' | t }}</a>
            <a routerLink="/collections" routerLinkActive="active">{{ 'nav.collections' | t }}</a>
            <a routerLink="/reasons" routerLinkActive="active">{{ 'nav.reasons' | t }}</a>
            <a routerLink="/products" routerLinkActive="active">{{ 'nav.products' | t }}</a>
            @if (auth.hasRole('Administrator', 'ComplianceOfficer', 'CreditOfficer', 'CollectionsAgent', 'Finance')) {
              <a routerLink="/support" routerLinkActive="active">{{ 'nav.support' | t }}</a>
              <a routerLink="/fraud" routerLinkActive="active">{{ 'nav.flags' | t }}</a>
            }
            <div class="nav-heading">{{ 'nav.complianceHeading' | t }}</div>
            <a routerLink="/compliance/registration" routerLinkActive="active">{{ 'nav.registration' | t }}</a>
            <a routerLink="/compliance/parameters" routerLinkActive="active">{{ 'nav.parameters' | t }}</a>
            <a routerLink="/compliance/templates" routerLinkActive="active">{{ 'nav.templates' | t }}</a>
            <a routerLink="/compliance/website" routerLinkActive="active">{{ 'nav.websiteContent' | t }}</a>
            <a routerLink="/site" target="_blank" rel="noopener">{{ 'nav.viewSite' | t }}</a>
            <a routerLink="/compliance/models" routerLinkActive="active">{{ 'nav.models' | t }}</a>
            <a routerLink="/compliance/calendar" routerLinkActive="active">{{ 'nav.calendar' | t }}</a>
            @if (auth.canViewAudit()) {
              <a routerLink="/compliance/console" routerLinkActive="active">{{ 'nav.console' | t }}</a>
              <a routerLink="/audit" routerLinkActive="active">{{ 'nav.audit' | t }}</a>
            }
            @if (auth.isAdministrator()) {
              <div class="nav-heading">{{ 'nav.adminHeading' | t }}</div>
              <a routerLink="/admin/users" routerLinkActive="active">{{ 'nav.users' | t }}</a>
            }
          } @else {
            <a routerLink="/account" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">{{ 'nav.account' | t }}</a>
            <a routerLink="/account/inbox" routerLinkActive="active">
              {{ 'nav.messages' | t }}
              @if (inbox.unread() > 0) {
                <span class="count" aria-hidden="true">{{ inbox.unread() }}</span>
                <span class="sr-only"> ({{ 'nav.unread' | t: { count: inbox.unread() } }})</span>
              }
            </a>
            <a routerLink="/account/verify" routerLinkActive="active">{{ 'nav.verify' | t }}</a>
            <a routerLink="/account/preferences" routerLinkActive="active">{{ 'nav.preferences' | t }}</a>
            <a routerLink="/account/information" routerLinkActive="active">{{ 'nav.information' | t }}</a>
            <a routerLink="/account/bank" routerLinkActive="active">{{ 'nav.bank' | t }}</a>
            <a routerLink="/apply" routerLinkActive="active">{{ 'nav.apply' | t }}</a>
            <a routerLink="/applications" routerLinkActive="active">{{ 'nav.myApplications' | t }}</a>
            <a routerLink="/loans" routerLinkActive="active">{{ 'nav.myLoans' | t }}</a>
          }
        </nav>
        <div class="user">
          @if (lending(); as l) {
            @if (l.registrationNumber && l.registrationStatus === 'Registered') {
              <span class="muted">{{ 'shell.ncr' | t }} {{ l.registrationNumber }}</span>
            }
          }
          <span>{{ 'shell.signedInAs' | t }} <strong>{{ auth.username() }}</strong> <span class="muted">({{ roleLabel() }})</span></span>
          <button class="btn" type="button" (click)="auth.logout()">{{ 'shell.signOut' | t }}</button>
        </div>
      </aside>
      <main class="main" id="main-content" tabindex="-1">
        @if (lending(); as l) {
          @if (l.emergencyStop || l.mode === 'Blocked') {
            <div class="banner bad" role="alert">{{ 'shell.frozen' | t }}</div>
          } @else if (l.isTest) {
            <div class="banner warn" role="status">{{ 'shell.testMode' | t }}</div>
          }
        }
        <router-outlet />
      </main>
    </div>
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly inbox = inject(InboxState);
  protected readonly lending = toSignal(inject(Api).lendingStatus().pipe(catchError(() => of(null))), { initialValue: null });

  constructor() {
    // The number of unread messages is checked after each page change, so reading a message updates the menu.
    if (!this.auth.isAdmin()) {
      inject(Router).events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => this.inbox.refresh());
      // The language saved on the account is used from the moment the person is signed in.
      inject(I18n).syncFromAccount();
    }
  }

  protected roleLabel(): string {
    return humanize(this.auth.role());
  }
}
