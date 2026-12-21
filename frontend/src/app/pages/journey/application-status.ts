import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, input, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { StatusView, nextRoute } from '../../core/journey';
import { ApplicationDetail } from '../applications/application-detail';
import { IdleGuard } from './idle-guard';

const POLL_MS = 3000;
const POLL_LIMIT = 15;

// 10.4: where the application stands, in plain words. The page says "approved" only when the API says the decision
// record and the assessment agree; every message shown is logged.
@Component({
  selector: 'app-application-status',
  imports: [RouterLink, DecimalPipe, DatePipe, IdleGuard],
  template: `
    <app-idle-guard />
    <div class="page">
      <div class="page-header"><h1>My application</h1>@if (status(); as s) { <span class="sub">{{ s.applicationNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (notice()) { <div class="alert success" role="status">{{ notice() }}</div> }

      @if (status(); as s) {
        <section class="card" aria-labelledby="state-title">
          <h2 id="state-title">{{ title(s.state) }}</h2>
          <p class="message" role="status" aria-live="polite">{{ s.message }}</p>
          @if (s.shouldPoll) {
            <p class="muted" aria-live="polite">{{ polling() ? 'Checking for the result…' : 'We stopped checking. Refresh this page to see if there is news.' }}</p>
          }
          <p class="muted">R{{ s.requestedAmount | number: '1.2-2' }} over {{ s.termMonths }} month{{ s.termMonths === 1 ? '' : 's' }}
            @if (s.submittedAt) { &middot; sent {{ s.submittedAt | date: 'medium' }} }</p>

          @switch (s.state) {
            @case ('Draft') { <div class="actions"><a class="btn primary" routerLink="/apply">Carry on with my application</a></div> }
            @case ('Approved') { <div class="actions"><a class="btn primary" [routerLink]="next(s)">See my quotation</a></div> }
            @case ('Expired') { <div class="actions"><a class="btn primary" [routerLink]="next(s)">Ask for a new quotation</a></div> }
            @case ('Signed') {
              @if (s.loanId) { <div class="actions"><a class="btn primary" [routerLink]="['/loans', s.loanId]">See my loan</a> <a class="btn" [routerLink]="['/loans', s.loanId, 'payout']">Set up my payout</a></div> }
              @if (!s.evidenceComplete) { <p class="muted">We are still finishing the paperwork for your agreement.</p> }
            }
          }

          @if (s.state === 'Referred' && s.progress?.understanding === 'WaitingForStaff') {
            <p>One of our staff members will call or write to explain the loan to you before we go on.</p>
          }
        </section>

        @if (s.offer; as o) {
          <section class="card mt" aria-labelledby="offer-title">
            <h2 id="offer-title">A smaller loan we can offer you</h2>
            <p>You asked for R{{ o.originalAmount | number: '1.2-2' }}. We can offer you <strong>R{{ o.offeredAmount | number: '1.2-2' }}</strong> over {{ o.termMonths }} months.</p>
            <table class="table">
              <tbody>
                <tr><td>Interest rate</td><td class="num">{{ o.monthlyRatePercent }}% a month</td></tr>
                <tr><td>Interest in total</td><td class="num">R{{ o.totalInterest | number: '1.2-2' }}</td></tr>
                <tr><td>Initiation fee (once)</td><td class="num">R{{ o.initiationFee | number: '1.2-2' }}</td></tr>
                <tr><td>Service fee</td><td class="num">R{{ o.serviceFeePerMonth | number: '1.2-2' }} a month</td></tr>
                <tr><td><strong>Total cost of the loan</strong></td><td class="num"><strong>R{{ o.totalCostOfCredit | number: '1.2-2' }}</strong></td></tr>
                <tr><td><strong>You pay back in total</strong></td><td class="num"><strong>R{{ o.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                <tr><td>First payment</td><td class="num">R{{ o.firstInstalment | number: '1.2-2' }}</td></tr>
              </tbody>
            </table>
            <p class="muted">{{ o.basis }} This offer is open until {{ o.expiresOn }}. We check everything again if you say yes, and then we send you a quotation. Saying yes does not sign anything.</p>
            <div class="actions">
              <button class="btn primary" type="button" [disabled]="busy()" (click)="answerOffer('accept')">Yes, I want the smaller loan</button>
              <button class="btn" type="button" [disabled]="busy()" (click)="answerOffer('decline')">No, thank you</button>
            </div>
          </section>
        }

        @if (s.state === 'Declined' || s.state === 'OfferedLowerAmount') {
          <section class="card mt" aria-labelledby="reason-title">
            <h2 id="reason-title">Why was this decision made?</h2>
            @if (s.reasonRequest; as r) {
              <p role="status">{{ r.message }}</p>
            } @else if (s.canAskForReasons) {
              <p>You have the right to ask us, in writing, for the main reason. We send it to you the way you asked us to send your documents.</p>
              <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="askForReasons()">Ask for the reason in writing</button></div>
            }
          </section>
        }

        @if (s.canWithdraw) {
          <section class="card mt" aria-labelledby="withdraw-title">
            <h2 id="withdraw-title">Change your mind?</h2>
            <p class="muted">You can withdraw your application at any time before you sign an agreement. You do not pay anything.</p>
            @if (!confirming()) {
              <button class="btn danger" type="button" (click)="confirming.set(true)">Withdraw my application</button>
            } @else {
              <p role="alert"><strong>Are you sure?</strong> We will stop working on this application.</p>
              <div class="actions">
                <button class="btn danger" type="button" [disabled]="busy()" (click)="withdraw()">Yes, withdraw it</button>
                <button class="btn" type="button" (click)="confirming.set(false)">No, keep it</button>
              </div>
            }
          </section>
        }

        <p class="mt"><a routerLink="/account">Back to my account</a></p>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.message { font-size: 1.1rem; } .btn { min-height: 44px; }`,
})
export class ApplicationStatusPage implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);

  protected readonly status = signal<StatusView | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly polling = signal(false);
  protected readonly confirming = signal(false);

  private id = 0;
  private polls = 0;
  private timer: ReturnType<typeof setTimeout> | null = null;
  private lastLogged: string | null = null;

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.load();
  }

  ngOnDestroy(): void {
    if (this.timer) clearTimeout(this.timer);
  }

  protected title(state: string): string {
    return ({
      Draft: 'Not sent yet', Received: 'We have your application', BeingAssessed: 'We are checking it', Referred: 'A staff member is looking at it',
      Approved: 'You can now see your quotation', OfferedLowerAmount: 'We can offer you a smaller loan', Declined: 'We cannot offer you a loan now',
      Expired: 'Your quotation has expired', Withdrawn: 'You withdrew this application', Signed: 'Your loan is in place',
    } as Record<string, string>)[state] ?? state;
  }

  protected next(s: StatusView): string[] {
    return nextRoute(s);
  }

  private load(): void {
    this.api.getJson<StatusView>(`journey/applications/${this.id}/status`).subscribe({
      next: (s) => { this.status.set(s); this.logShown(s); this.schedule(s); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  // An automatic decision appears in the same session: ask again every few seconds for a short while.
  private schedule(s: StatusView): void {
    if (this.timer) clearTimeout(this.timer);
    this.polling.set(false);
    if (!s.shouldPoll || this.polls >= POLL_LIMIT) return;
    this.polling.set(true);
    this.polls++;
    this.timer = setTimeout(() => this.load(), POLL_MS);
  }

  // Each different message the person sees is logged once with the state it described.
  private logShown(s: StatusView): void {
    const key = `${s.state}|${s.message}`;
    if (this.lastLogged === key) return;
    this.lastLogged = key;
    this.api.postJson<StatusView>(`journey/applications/${this.id}/outcome-views`, {}).subscribe({ error: () => undefined });
  }

  private act(call: ReturnType<Api['postJson']>, done?: string): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.confirming.set(false); if (done) this.notice.set(done); this.polls = 0; this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected withdraw(): void {
    this.act(this.api.postJson(`journey/applications/${this.id}/withdraw`), 'Your application was withdrawn.');
  }

  protected askForReasons(): void {
    this.act(this.api.postJson(`journey/applications/${this.id}/reasons`), 'We have your request.');
  }

  protected answerOffer(decision: 'accept' | 'decline'): void {
    this.act(this.api.postJson(`journey/applications/${this.id}/offer/${decision}`), decision === 'accept' ? 'Thank you. We have checked again and made your quotation.' : 'We have noted that you do not want the smaller loan.');
  }
}

// Staff keep the full detail page. An applicant sees the plain status page.
@Component({
  selector: 'app-application-entry',
  imports: [ApplicationDetail, ApplicationStatusPage],
  template: `@if (auth.isAdmin()) { <app-application-detail [id]="id()" /> } @else { <app-application-status /> }`,
})
export class ApplicationEntry {
  protected readonly auth = inject(AuthService);
  readonly id = input.required<string>();
}
