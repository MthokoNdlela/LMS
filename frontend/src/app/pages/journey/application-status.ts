import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, input, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { StatusView, nextRoute } from '../../core/journey';
import { ApplicationDetail } from '../applications/application-detail';
import { IdleGuard } from './idle-guard';
import { I18n, TranslatePipe } from '../../core/i18n';

const POLL_MS = 3000;
const POLL_LIMIT = 15;

// 10.4: where the application stands, in plain words. The page says "approved" only when the API says the decision
// record and the assessment agree; every message shown is logged.
@Component({
  selector: 'app-application-status',
  imports: [RouterLink, DecimalPipe, DatePipe, IdleGuard, TranslatePipe],
  template: `
    <app-idle-guard />
    <div class="page">
      <div class="page-header"><h1>{{ 'status.title' | t }}</h1>@if (status(); as s) { <span class="sub">{{ s.applicationNumber }}</span> }</div>
      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (notice()) { <div class="alert success">{{ notice() }}</div> }</div>

      @if (status(); as s) {
        <section class="card" aria-labelledby="state-title">
          <h2 id="state-title">{{ title(s.state) }}</h2>
          <p class="message" role="status" aria-live="polite">{{ s.message }}</p>
          @if (s.shouldPoll) {
            <p class="muted" aria-live="polite">{{ (polling() ? 'status.checking' : 'status.stopped') | t }}</p>
          }
          <p class="muted">{{ 'status.summary' | t: { amount: (s.requestedAmount | number: '1.2-2'), months: s.termMonths } }}
            @if (s.submittedAt) { &middot; {{ 'status.sent' | t }} {{ s.submittedAt | date: 'medium' }} }</p>

          @switch (s.state) {
            @case ('Draft') { <div class="actions"><a class="btn primary" routerLink="/apply">{{ 'status.carryOn' | t }}</a></div> }
            @case ('Approved') { <div class="actions"><a class="btn primary" [routerLink]="next(s)">{{ 'status.seeQuote' | t }}</a></div> }
            @case ('Expired') { <div class="actions"><a class="btn primary" [routerLink]="next(s)">{{ 'status.newQuote' | t }}</a></div> }
            @case ('Signed') {
              @if (s.loanId) { <div class="actions"><a class="btn primary" [routerLink]="['/loans', s.loanId]">{{ 'settle.seeLoan' | t }}</a> <a class="btn" [routerLink]="['/loans', s.loanId, 'payout']">{{ 'status.payout' | t }}</a></div> }
              @if (!s.evidenceComplete) { <p class="muted">{{ 'status.paperwork' | t }}</p> }
            }
          }

          @if (s.state === 'Referred' && s.progress?.understanding === 'WaitingForStaff') {
            <p>{{ 'status.staffCall' | t }}</p>
          }
        </section>

        @if (s.offer; as o) {
          <section class="card mt" aria-labelledby="offer-title">
            <h2 id="offer-title">{{ 'status.offerTitle' | t }}</h2>
            <p>{{ 'status.offerText' | t: { asked: (o.originalAmount | number: '1.2-2'), offered: (o.offeredAmount | number: '1.2-2'), months: o.termMonths } }}</p>
            <table class="table">
              <caption class="sr-only">{{ 'status.offerTitle' | t }}</caption>
              <tbody>
                <tr><td>{{ 'status.rate' | t }}</td><td class="num">{{ o.monthlyRatePercent }}% {{ 'status.aMonth' | t }}</td></tr>
                <tr><td>{{ 'status.interestTotal' | t }}</td><td class="num">R{{ o.totalInterest | number: '1.2-2' }}</td></tr>
                <tr><td>{{ 'status.initiation' | t }}</td><td class="num">R{{ o.initiationFee | number: '1.2-2' }}</td></tr>
                <tr><td>{{ 'status.serviceFee' | t }}</td><td class="num">R{{ o.serviceFeePerMonth | number: '1.2-2' }} {{ 'status.aMonth' | t }}</td></tr>
                <tr><td><strong>{{ 'status.totalCost' | t }}</strong></td><td class="num"><strong>R{{ o.totalCostOfCredit | number: '1.2-2' }}</strong></td></tr>
                <tr><td><strong>{{ 'status.totalBack' | t }}</strong></td><td class="num"><strong>R{{ o.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                <tr><td>{{ 'status.firstPayment' | t }}</td><td class="num">R{{ o.firstInstalment | number: '1.2-2' }}</td></tr>
              </tbody>
            </table>
            <p class="muted">{{ o.basis }} {{ 'status.openUntil' | t }} {{ o.expiresOn }}. {{ 'status.offerNote' | t }}</p>
            <div class="actions">
              <button class="btn primary" type="button" [disabled]="busy()" (click)="answerOffer('accept')">{{ 'status.yes' | t }}</button>
              <button class="btn" type="button" [disabled]="busy()" (click)="answerOffer('decline')">{{ 'status.no' | t }}</button>
            </div>
          </section>
        }

        @if (s.state === 'Declined' || s.state === 'OfferedLowerAmount') {
          <section class="card mt" aria-labelledby="reason-title">
            <h2 id="reason-title">{{ 'status.whyTitle' | t }}</h2>
            @if (s.reasonRequest; as r) {
              <p role="status">{{ r.message }}</p>
            } @else if (s.canAskForReasons) {
              <p>{{ 'status.whyText' | t }}</p>
              <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="askForReasons()">{{ 'status.askWhy' | t }}</button></div>
            }
          </section>
        }

        @if (s.canWithdraw) {
          <section class="card mt" aria-labelledby="withdraw-title">
            <h2 id="withdraw-title">{{ 'status.changeMind' | t }}</h2>
            <p class="muted">{{ 'status.withdrawText' | t }}</p>
            @if (!confirming()) {
              <button class="btn danger" type="button" (click)="confirming.set(true)">{{ 'status.withdraw' | t }}</button>
            } @else {
              <p role="alert"><strong>{{ 'status.sure' | t }}</strong> {{ 'status.sureText' | t }}</p>
              <div class="actions">
                <button class="btn danger" type="button" [disabled]="busy()" (click)="withdraw()">{{ 'status.yesWithdraw' | t }}</button>
                <button class="btn" type="button" (click)="confirming.set(false)">{{ 'status.keep' | t }}</button>
              </div>
            }
          </section>
        }

        <p class="mt"><a routerLink="/account">{{ 'inbox.back' | t }}</a></p>
      } @else if (!error()) { <p>{{ 'common.loading' | t }}</p> }
    </div>
  `,
  styles: `.message { font-size: 1.1rem; } .btn { min-height: 44px; }`,
})
export class ApplicationStatusPage implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);
  private readonly i18n = inject(I18n);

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
    const key = `status.state.${state}`;
    const text = this.i18n.t(key);
    return text === key ? state : text;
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
    this.act(this.api.postJson(`journey/applications/${this.id}/withdraw`), this.i18n.t('status.withdrawn'));
  }

  protected askForReasons(): void {
    this.act(this.api.postJson(`journey/applications/${this.id}/reasons`), this.i18n.t('status.haveRequest'));
  }

  protected answerOffer(decision: 'accept' | 'decline'): void {
    this.act(this.api.postJson(`journey/applications/${this.id}/offer/${decision}`), this.i18n.t(decision === 'accept' ? 'status.accepted' : 'status.declinedOffer'));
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
