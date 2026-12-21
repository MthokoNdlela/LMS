import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { catchError, of } from 'rxjs';
import { Api } from '../core/api';
import { AuthService } from '../core/auth.service';
import { humanize } from '../core/format';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="shell">
      <aside class="sidebar">
        <div class="brand">Loan Management</div>
        <nav>
          @if (auth.isAdmin()) {
            <a routerLink="/dashboard" routerLinkActive="active">Dashboard</a>
            <a routerLink="/customers" routerLinkActive="active">Customers</a>
            <a routerLink="/applications" routerLinkActive="active">Applications</a>
            <a routerLink="/loans" routerLinkActive="active">Loans</a>
            <a routerLink="/payouts" routerLinkActive="active">Payouts</a>
            <a routerLink="/collections" routerLinkActive="active">Collections and legal</a>
            <a routerLink="/reasons" routerLinkActive="active">Requests for reasons</a>
            <a routerLink="/products" routerLinkActive="active">Loan products</a>
            <div class="nav-heading">Compliance</div>
            <a routerLink="/compliance/registration" routerLinkActive="active">Registration</a>
            <a routerLink="/compliance/parameters" routerLinkActive="active">Legal parameters</a>
            <a routerLink="/compliance/templates" routerLinkActive="active">Document templates</a>
            <a routerLink="/compliance/website" routerLinkActive="active">Website content</a>
            <a routerLink="/site" target="_blank" rel="noopener">View the public site</a>
            <a routerLink="/compliance/models" routerLinkActive="active">Scoring models</a>
            <a routerLink="/compliance/calendar" routerLinkActive="active">Calendar &amp; business days</a>
            @if (auth.canViewAudit()) {
              <a routerLink="/compliance/console" routerLinkActive="active">Compliance console</a>
              <a routerLink="/audit" routerLinkActive="active">Audit log</a>
            }
            @if (auth.isAdministrator()) {
              <div class="nav-heading">Administration</div>
              <a routerLink="/admin/users" routerLinkActive="active">Users &amp; roles</a>
            }
          } @else {
            <a routerLink="/home" routerLinkActive="active">My account</a>
            <a routerLink="/account/verify" routerLinkActive="active">Verify my details</a>
            <a routerLink="/account/preferences" routerLinkActive="active">My preferences</a>
            <a routerLink="/account/bank" routerLinkActive="active">My bank account</a>
            <a routerLink="/apply" routerLinkActive="active">Apply for a loan</a>
            <a routerLink="/applications" routerLinkActive="active">My applications</a>
            <a routerLink="/loans" routerLinkActive="active">My loans</a>
          }
        </nav>
        <div class="user">
          @if (lending(); as l) {
            @if (l.registrationNumber && l.registrationStatus === 'Registered') {
              <span class="muted">NCR registration {{ l.registrationNumber }}</span>
            }
          }
          <span>Signed in as <strong>{{ auth.username() }}</strong> <span class="muted">({{ roleLabel() }})</span></span>
          <button class="btn" type="button" (click)="auth.logout()">Sign out</button>
        </div>
      </aside>
      <main class="main">
        @if (lending(); as l) {
          @if (l.emergencyStop || l.mode === 'Blocked') {
            <div class="banner bad">New lending is frozen. Existing loans can still be serviced.</div>
          } @else if (l.isTest) {
            <div class="banner warn">TEST MODE: nothing here is a real loan, no money moves and every document is marked TEST.</div>
          }
        }
        <router-outlet />
      </main>
    </div>
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly lending = toSignal(inject(Api).lendingStatus().pipe(catchError(() => of(null))), { initialValue: null });

  protected roleLabel(): string {
    return humanize(this.auth.role());
  }
}
