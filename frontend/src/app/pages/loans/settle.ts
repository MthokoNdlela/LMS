import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { today } from '../../core/format';
import {
  ONLINE_METHODS, OnlineMethod, OnlinePaymentView, PayOptions, SETTLEMENT_DAYS_AHEAD, SettlementPreview, SettlementStatement, addDays, newPaymentKey, paymentStatusText,
  settlementDateError,
} from '../../core/payments';
import { Badge } from '../../shared/badge';

// 10.10: settle the loan early, with no penalty. The consumer picks a date and sees the itemised amount. They can ask for
// a settlement statement, which holds the amount for the validity period, and pay it by instant EFT or card.
@Component({
  selector: 'app-settle',
  imports: [DatePipe, DecimalPipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header"><h1>Settle my loan</h1>@if (options(); as o) { <span class="sub">{{ o.loanNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

      @if (result(); as r) {
        <section class="card" aria-labelledby="res-title" aria-live="polite">
          <h2 id="res-title">Your payment <app-badge [value]="r.status" /></h2>
          <p>{{ r.message }}</p>
          <p class="muted">Reference {{ r.reference }}. Status: {{ statusText(r.status) }}.</p>
          @if (r.loanSettled) {
            <p role="status"><strong>Your loan is paid up.</strong> We have sent you a paid-up letter, and a copy is kept in your documents. We will report that the loan is settled to the credit bureau.</p>
          }
          <div class="actions"><a class="btn primary" [routerLink]="['/loans', r.loanId]">See my loan</a> <a class="btn" routerLink="/account">My account and documents</a></div>
        </section>
      } @else if (options(); as o) {
        @if (o.testMode) { <div class="alert info">TEST: no real money moves. Payments here are simulated.</div> }
        @if (!o.canPay) { <div class="alert warn" role="status">{{ o.cannotPayReason }}</div> } @else {
          <section class="card" aria-labelledby="date-title">
            <h2 id="date-title">What it costs to settle</h2>
            <p class="muted">You may settle at any time. We do not charge a fee or a penalty for settling early. Interest and fees that you have not yet earned are left out.</p>
            <div class="row">
              <label for="date">Settle on</label>
              <input id="date" type="date" [min]="todayIso" [max]="maxIso" [value]="date()" (change)="date.set($any($event.target).value)" />
              <button class="btn" type="button" [disabled]="busy()" (click)="show()">Show me the amount</button>
            </div>
          </section>

          @if (preview(); as p) {
            <section class="card mt" aria-labelledby="fig-title" aria-live="polite">
              <h2 id="fig-title">Settlement on {{ p.date | date: 'd MMMM yyyy' }}</h2>
              <table class="table">
                <tbody>
                  <tr><td>The amount you borrowed that is still owed</td><td class="num">R{{ p.principal | number: '1.2-2' }}</td></tr>
                  <tr><td>Interest up to that date</td><td class="num">R{{ p.interest | number: '1.2-2' }}</td></tr>
                  <tr><td>Fees up to that date</td><td class="num">R{{ p.fees | number: '1.2-2' }}</td></tr>
                  <tr><td>Fee for paying</td><td class="num">R0.00 (we add none)</td></tr>
                  <tr><td><strong>Total to settle</strong></td><td class="num"><strong>R{{ p.total | number: '1.2-2' }}</strong></td></tr>
                  <tr><td class="muted">Interest and fees you do not pay because you settle early</td><td class="num muted">R{{ p.unearnedWaived | number: '1.2-2' }}</td></tr>
                </tbody>
              </table>
              <p>{{ p.explanation }}</p>
              <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="statement()">Give me a settlement statement</button></div>
            </section>

            @if (p.statements.length > 0) {
              <section class="card mt" aria-labelledby="st-title">
                <h2 id="st-title">My settlement statements</h2>
                <p class="muted">Each amount is held until the date shown. We sent you a copy.</p>
                <table class="table">
                  <thead><tr><th>Statement</th><th>For</th><th class="num">Amount</th><th>Held until</th><th></th></tr></thead>
                  <tbody>
                    @for (s of p.statements; track s.id) {
                      <tr>
                        <td>{{ s.number }}</td><td class="nowrap">{{ s.settlementDate | date: 'mediumDate' }}</td><td class="num">R{{ s.total | number: '1.2-2' }}</td>
                        <td class="nowrap">{{ s.validUntil | date: 'mediumDate' }}</td>
                        <td>
                          @if (s.payable) { <button class="btn" type="button" [disabled]="busy()" (click)="pay(s)">Pay this statement</button> }
                          @else { <span class="muted">You can pay it from {{ s.settlementDate | date: 'mediumDate' }}</span> }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </section>
            }
          }

          <section class="card mt" aria-labelledby="pay-title">
            <h2 id="pay-title">Pay the settlement amount today</h2>
            <p>Today you would pay <strong>R{{ o.settlementToday | number: '1.2-2' }}</strong> to settle. We add no fee.</p>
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
            <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="pay(null)">Pay R{{ o.settlementToday | number: '1.2-2' }} and settle my loan</button></div>
          </section>
        }
        <p class="mt"><a [routerLink]="['/loans', o.loanId, 'pay']">I only want to pay part of what I owe</a> · <a [routerLink]="['/loans', o.loanId]">Back to my loan</a></p>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.btn { min-height: 44px; } input, select { min-height: 44px; } .check { display: flex; gap: 10px; align-items: center; min-height: 44px; } .check input { width: 22px; height: 22px; }
    fieldset { border: none; padding: 0; margin: 0 0 12px; }`,
})
export class Settle implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);

  private id = 0;
  private key = newPaymentKey();
  protected readonly todayIso = today();
  protected readonly maxIso = addDays(today(), SETTLEMENT_DAYS_AHEAD);
  protected readonly methods = ONLINE_METHODS;
  protected readonly statusText = paymentStatusText;
  protected readonly options = signal<PayOptions | null>(null);
  protected readonly preview = signal<SettlementPreview | null>(null);
  protected readonly result = signal<OnlinePaymentView | null>(null);
  protected readonly date = signal(today());
  protected readonly method = signal<OnlineMethod>('InstantEft');
  protected readonly outcome = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.api.getJson<PayOptions>(`pay/loans/${this.id}/options`).subscribe({ next: (o) => { this.options.set(o); if (o.canPay) this.show(); }, error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected show(): void {
    const bad = settlementDateError(this.date(), this.todayIso);
    if (bad) { this.error.set(bad); return; }
    this.error.set(null);
    this.busy.set(true);
    this.api.getJson<SettlementPreview>(`pay/loans/${this.id}/settlement`, { date: this.date() }).subscribe({
      next: (p) => { this.busy.set(false); this.preview.set(p); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected statement(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<SettlementStatement>(`pay/loans/${this.id}/settlement-statement`, { date: this.date() }).subscribe({
      next: () => { this.busy.set(false); this.show(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected pay(statement: SettlementStatement | null): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<OnlinePaymentView>(`pay/loans/${this.id}/settle`, {
      method: this.method(), statementId: statement?.id ?? null, idempotencyKey: this.key, testOutcome: this.outcome() || null,
    }).subscribe({
      next: (r) => { this.busy.set(false); this.result.set(r); this.key = newPaymentKey(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
