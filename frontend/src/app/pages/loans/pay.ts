import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import {
  AllocationPreview, ONLINE_METHODS, OnlineMethod, OnlinePaymentView, PayOptions, PaymentHistoryRow, allocationParts, amountError, newPaymentKey, paymentStatusText,
} from '../../core/payments';
import { Badge } from '../../shared/badge';

// 10.10: pay any amount, at any time, by instant EFT or card. The screen shows where the money goes (interest, then fees,
// then the amount borrowed) before and after paying. There is no fee line, because we add no fee.
@Component({
  selector: 'app-pay',
  imports: [DatePipe, DecimalPipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header"><h1>Pay my loan</h1>@if (options(); as o) { <span class="sub">{{ o.loanNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

      @if (options(); as o) {
        @if (o.testMode) { <div class="alert info">TEST: no real money moves. Payments here are simulated.</div> }
        <div class="stats">
          <div class="stat"><div class="label">I owe in total</div><div class="value">R{{ o.outstanding | number: '1.2-2' }}</div></div>
          <div class="stat" [class.bad]="o.arrears > 0"><div class="label">Overdue now</div><div class="value">R{{ o.arrears | number: '1.2-2' }}</div></div>
          @if (o.nextInstalment !== null) { <div class="stat"><div class="label">Next instalment</div><div class="value">R{{ o.nextInstalment | number: '1.2-2' }}</div><div class="muted">due {{ o.nextDueDate | date: 'mediumDate' }}</div></div> }
          <div class="stat"><div class="label">To settle today</div><div class="value">R{{ o.settlementToday | number: '1.2-2' }}</div></div>
        </div>

        @if (!o.canPay) {
          <div class="alert warn" role="status">{{ o.cannotPayReason }}</div>
        } @else {
          <section class="card mt" aria-labelledby="pay-title">
            <h2 id="pay-title">Make a payment</h2>
            <p>{{ o.allocationOrder }}</p>
            <p><strong>{{ o.noFeeStatement }}</strong></p>

            <div class="field">
              <label for="amount">Amount in rand (up to R{{ o.settlementToday | number: '1.2-2' }})</label>
              <input id="amount" inputmode="decimal" autocomplete="off" [value]="amount()" (input)="onAmount($any($event.target).value)" />
            </div>

            <fieldset class="field">
              <legend>How do you want to pay?</legend>
              @for (m of methods; track m.value) {
                <label class="check"><input type="radio" name="method" [value]="m.value" [checked]="method() === m.value" (change)="method.set(m.value)" /> {{ m.label }}</label>
              }
            </fieldset>

            @if (o.testMode) {
              <div class="field">
                <label for="outcome">Test only: what should the pretend payment do?</label>
                <select id="outcome" (change)="outcome.set($any($event.target).value)">
                  <option value="">Succeed</option><option value="Pending">Wait for confirmation</option><option value="Failed">Fail</option>
                </select>
              </div>
            }

            <div class="actions">
              <button class="btn" type="button" [disabled]="busy()" (click)="preview(o.settlementToday)">Show me where my money goes</button>
              <button class="btn primary" type="button" [disabled]="busy()" (click)="pay(o.settlementToday)">Pay R{{ shownAmount() | number: '1.2-2' }}</button>
            </div>
          </section>

          @if (prev(); as p) {
            <section class="card mt" aria-labelledby="prev-title" aria-live="polite">
              <h2 id="prev-title">Where R{{ p.amount | number: '1.2-2' }} goes</h2>
              <table class="table">
                <thead><tr><th>Part of your payment</th><th class="num">Amount</th></tr></thead>
                <tbody>
                  @for (part of parts(p); track part.label) { <tr><td>{{ part.label }}</td><td class="num">R{{ part.amount | number: '1.2-2' }}</td></tr> }
                  <tr><td>Fee for paying</td><td class="num">R0.00 (we add none)</td></tr>
                  <tr><td><strong>Total you pay</strong></td><td class="num"><strong>R{{ p.amount | number: '1.2-2' }}</strong></td></tr>
                </tbody>
              </table>
              <h3>What you owe</h3>
              <table class="table">
                <thead><tr><th></th><th class="num">Before</th><th class="num">After</th></tr></thead>
                <tbody>
                  <tr><td>Interest</td><td class="num">R{{ p.before.interest | number: '1.2-2' }}</td><td class="num">R{{ p.after.interest | number: '1.2-2' }}</td></tr>
                  <tr><td>Fees</td><td class="num">R{{ p.before.fees | number: '1.2-2' }}</td><td class="num">R{{ p.after.fees | number: '1.2-2' }}</td></tr>
                  <tr><td>The amount you borrowed</td><td class="num">R{{ p.before.principal | number: '1.2-2' }}</td><td class="num">R{{ p.after.principal | number: '1.2-2' }}</td></tr>
                  <tr><td><strong>Total</strong></td><td class="num"><strong>R{{ p.before.total | number: '1.2-2' }}</strong></td><td class="num"><strong>R{{ p.after.total | number: '1.2-2' }}</strong></td></tr>
                </tbody>
              </table>
              @if (p.settles) { <p role="status"><span class="badge good">Pays off your loan</span> This is the whole amount owed today. You can also <a [routerLink]="['/loans', o.loanId, 'settle']">settle now</a>.</p> }
            </section>
          }
        }

        @if (result(); as r) {
          <section class="card mt" aria-labelledby="res-title" aria-live="polite">
            <h2 id="res-title">Your payment <app-badge [value]="r.status" /></h2>
            <p>{{ r.message }}</p>
            <p class="muted">Reference {{ r.reference }}. Status: {{ statusText(r.status) }}.</p>
            @if (r.status === 'Succeeded') {
              <table class="table"><tbody>
                @for (part of parts(r); track part.label) { <tr><td>{{ part.label }}</td><td class="num">R{{ part.amount | number: '1.2-2' }}</td></tr> }
              </tbody></table>
            }
          </section>
        }

        <section class="card mt" aria-labelledby="hist-title">
          <h2 id="hist-title">My payments</h2>
          @if (history().length === 0) { <div class="empty">No payments yet.</div> } @else {
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Date</th><th>How</th><th class="num">Amount</th><th>Status</th><th class="num">Interest</th><th class="num">Fees</th><th class="num">Borrowed</th></tr></thead>
                <tbody>
                  @for (h of history(); track $index) {
                    <tr>
                      <td class="nowrap">{{ h.date | date: 'mediumDate' }}</td>
                      <td>{{ h.method }}</td>
                      <td class="num">R{{ h.amount | number: '1.2-2' }}</td>
                      <td><app-badge [value]="h.status" /> <span class="muted">{{ statusText(h.status) }}</span></td>
                      <td class="num">{{ h.interest === null ? '' : 'R' + (h.interest | number: '1.2-2') }}</td>
                      <td class="num">{{ h.fees === null ? '' : 'R' + (h.fees | number: '1.2-2') }}</td>
                      <td class="num">{{ h.principal === null ? '' : 'R' + (h.principal | number: '1.2-2') }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </section>

        <p class="mt"><a [routerLink]="['/loans', o.loanId, 'settle']">I want to settle my loan</a> · <a [routerLink]="['/loans', o.loanId]">Back to my loan</a></p>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.btn { min-height: 44px; } input[type='text'], input:not([type]), select { min-height: 44px; }
    .check { display: flex; gap: 10px; align-items: center; min-height: 44px; } .check input { width: 22px; height: 22px; }
    fieldset { border: none; padding: 0; margin: 0 0 12px; }`,
})
export class Pay implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);

  private id = 0;
  private key = newPaymentKey();
  protected readonly methods = ONLINE_METHODS;
  protected readonly options = signal<PayOptions | null>(null);
  protected readonly history = signal<PaymentHistoryRow[]>([]);
  protected readonly prev = signal<AllocationPreview | null>(null);
  protected readonly result = signal<OnlinePaymentView | null>(null);
  protected readonly amount = signal('');
  protected readonly method = signal<OnlineMethod>('InstantEft');
  protected readonly outcome = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly parts = allocationParts;
  protected readonly statusText = paymentStatusText;

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.refresh();
  }

  private refresh(): void {
    this.api.getJson<PayOptions>(`pay/loans/${this.id}/options`).subscribe({ next: (o) => this.options.set(o), error: (e: unknown) => this.error.set(apiError(e)) });
    this.api.getJson<PaymentHistoryRow[]>(`pay/loans/${this.id}/payments`).subscribe({ next: (h) => this.history.set(h), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected shownAmount(): number {
    const n = Number(this.amount().replace(/[\sR]/g, '').replace(',', '.'));
    return Number.isFinite(n) && n > 0 ? n : 0;
  }

  protected onAmount(value: string): void {
    this.amount.set(value);
    this.prev.set(null);
  }

  protected preview(most: number): void {
    const bad = amountError(this.amount(), most);
    if (bad) { this.error.set(bad); return; }
    this.error.set(null);
    this.busy.set(true);
    this.api.postJson<AllocationPreview>(`pay/loans/${this.id}/preview`, { amount: this.shownAmount() }).subscribe({
      next: (p) => { this.busy.set(false); this.prev.set(p); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected pay(most: number): void {
    const bad = amountError(this.amount(), most);
    if (bad) { this.error.set(bad); return; }
    this.error.set(null);
    this.busy.set(true);
    this.api.postJson<OnlinePaymentView>(`pay/loans/${this.id}/payments`, {
      amount: this.shownAmount(), method: this.method(), idempotencyKey: this.key, testOutcome: this.outcome() || null,
    }).subscribe({
      next: (r) => { this.busy.set(false); this.result.set(r); this.prev.set(null); this.amount.set(''); this.key = newPaymentKey(); this.refresh(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
