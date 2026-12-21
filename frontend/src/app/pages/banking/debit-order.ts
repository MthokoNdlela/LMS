import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { DebitOrderScreen } from '../../core/payments';
import { StepUp } from '../../shared/step-up';

// 10.8: the debit order authority (section 124). It shows the named account, what it is for, how much and when, in plain
// words. The consumer agrees with an empty tick box and a fresh security code. The words and their version are stored.
@Component({
  selector: 'app-debit-order',
  imports: [DatePipe, DecimalPipe, RouterLink, StepUp],
  template: `
    <div class="page">
      <div class="page-header"><h1>Debit order</h1>@if (screen(); as s) { <span class="sub">{{ s.loanNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }

      @if (screen(); as s) {
        @if (s.authorityId) {
          <section class="card" aria-labelledby="done-title">
            <h2 id="done-title">Your debit order is set up</h2>
            <p>You agreed on {{ s.consentedAt | date: 'medium' }}. @if (s.form27Sent) { We have sent you the notice (Form 27) before any money is collected. }</p>
            <pre class="document">{{ s.wordingText }}</pre>
            <p class="muted">You can still pay any amount yourself, at any time, by instant EFT or card.</p>
          </section>
        } @else if (!s.accountReady) {
          <section class="card" aria-labelledby="need-title">
            <h2 id="need-title">First, your bank account</h2>
            <p>{{ s.accountProblem }}</p>
            <div class="actions"><a class="btn primary" routerLink="/account/bank">Go to my bank account</a></div>
          </section>
        } @else {
          <section class="card" aria-labelledby="what-title">
            <h2 id="what-title">What you are agreeing to</h2>
            <dl class="details">
              <dt>Your account</dt><dd>{{ s.bankName }} {{ s.accountType }} account {{ s.accountMasked }}, held by {{ s.holderName }}</dd>
              <dt>What it is for</dt><dd>{{ s.obligation }}</dd>
              <dt>How much</dt><dd>{{ s.amountText }}</dd>
              <dt>When</dt><dd>On or after each due date, until that instalment is paid.</dd>
            </dl>
            <h3>The due dates</h3>
            <ul>@for (d of s.dates; track d) { <li>{{ d | date: 'd MMMM yyyy' }}</li> }</ul>
            <h3>The full wording</h3>
            <pre class="document">{{ s.wordingText }}</pre>
            <p class="muted">Before the first collection we send you a notice (Form 27). You can cancel at any time by telling us.</p>
          </section>

          <section class="card mt" aria-labelledby="agree-title">
            <h2 id="agree-title">Agree</h2>
            @if (!token()) {
              <app-step-up (verified)="token.set($event)" />
            } @else {
              <p role="status"><span class="badge good">Checked</span> Now tick the box and agree.</p>
            }
            <div class="field">
              <label class="check"><input type="checkbox" [checked]="agreed()" (change)="agreed.set($any($event.target).checked)" /> I have read the wording above and I agree to this debit order on my account.</label>
            </div>
            <div class="actions">
              <button class="btn primary" type="button" [disabled]="busy() || !token() || !agreed()" (click)="agree(s.wordingVersion)">I agree to the debit order</button>
            </div>
          </section>

          @if (!s.mandatory) {
            <section class="card mt" aria-labelledby="alt-title">
              <h2 id="alt-title">Or pay yourself</h2>
              <p>{{ s.alternativeText }}</p>
              @if (s.choice === 'OnlinePayment') {
                <p role="status"><span class="badge good">Chosen</span> You said you will pay yourself.</p>
              } @else {
                <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="payMyself()">I will pay myself, with no debit order</button></div>
              }
            </section>
          } @else {
            <p class="muted mt">A debit order is needed for this loan. You can still pay extra, at any time, by instant EFT or card.</p>
          }
        }
        <p class="mt"><a [routerLink]="['/loans', s.loanId, 'payout']">See the payout steps</a> · <a [routerLink]="['/loans', s.loanId]">Back to my loan</a></p>
        <p class="muted">Your maximum instalment is R{{ s.maxAmount | number: '1.2-2' }}.</p>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.btn { min-height: 44px; } .check { display: flex; gap: 10px; align-items: flex-start; min-height: 44px; } .check input { width: 24px; height: 24px; margin-top: 2px; }
    .document { white-space: pre-wrap; background: var(--surface-2, #f6f7f9); padding: 12px; border-radius: 8px; }`,
})
export class DebitOrder implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);

  private id = 0;
  protected readonly screen = signal<DebitOrderScreen | null>(null);
  protected readonly token = signal<string | null>(null);
  protected readonly agreed = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.api.getJson<DebitOrderScreen>(`banking/loans/${this.id}/debit-order`).subscribe({ next: (s) => this.screen.set(s), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected agree(wordingVersion: string): void {
    this.run(this.api.postJson<DebitOrderScreen>(`banking/loans/${this.id}/debit-order`, { agreed: this.agreed(), wordingVersion, stepUpToken: this.token() }), 'Thank you. Your debit order is set up.');
  }

  protected payMyself(): void {
    this.run(this.api.postJson<DebitOrderScreen>(`banking/loans/${this.id}/online-payment-choice`), 'Noted. You will pay yourself by instant EFT or card.');
  }

  private run(call: Observable<DebitOrderScreen>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: (s) => { this.busy.set(false); this.screen.set(s); this.message.set(ok); this.token.set(null); this.agreed.set(false); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
