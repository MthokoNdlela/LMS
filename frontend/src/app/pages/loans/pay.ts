import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import {
  AllocationPreview, ONLINE_METHODS, OnlineMethod, OnlinePaymentView, PayOptions, PaymentHistoryRow, allocationParts, amountError, newPaymentKey, paymentStatusText,
} from '../../core/payments';
import { Badge } from '../../shared/badge';
import { TranslatePipe } from '../../core/i18n';

// 10.10: pay any amount, at any time, by instant EFT or card. The screen shows where the money goes (interest, then fees,
// then the amount borrowed) before and after paying. There is no fee line, because we add no fee.
@Component({
  selector: 'app-pay',
  imports: [DatePipe, DecimalPipe, RouterLink, Badge, TranslatePipe],
  template: `
    <div class="page">
      <div class="page-header"><h1>{{ 'pay.title' | t }}</h1>@if (options(); as o) { <span class="sub">{{ o.loanNumber }}</span> }</div>
      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>

      @if (options(); as o) {
        @if (o.testMode) { <div class="alert info">{{ 'pay.test' | t }}</div> }
        <div class="stats">
          <div class="stat"><div class="label">{{ 'pay.owe' | t }}</div><div class="value">R{{ o.outstanding | number: '1.2-2' }}</div></div>
          <div class="stat" [class.bad]="o.arrears > 0"><div class="label">{{ 'pay.overdue' | t }}</div><div class="value">R{{ o.arrears | number: '1.2-2' }}</div></div>
          @if (o.nextInstalment !== null) { <div class="stat"><div class="label">{{ 'home.next' | t }}</div><div class="value">R{{ o.nextInstalment | number: '1.2-2' }}</div><div class="muted">{{ 'home.due' | t }} {{ o.nextDueDate | date: 'mediumDate' }}</div></div> }
          <div class="stat"><div class="label">{{ 'home.settleToday' | t }}</div><div class="value">R{{ o.settlementToday | number: '1.2-2' }}</div></div>
        </div>

        @if (!o.canPay) {
          <div class="alert warn" role="status">{{ o.cannotPayReason }}</div>
        } @else {
          <section class="card mt" aria-labelledby="pay-title">
            <h2 id="pay-title">{{ 'pay.make' | t }}</h2>
            <p>{{ o.allocationOrder }}</p>
            <p><strong>{{ o.noFeeStatement }}</strong></p>

            <div class="field">
              <label for="amount">{{ 'pay.amount' | t: { max: (o.settlementToday | number: '1.2-2') } }}</label>
              <input id="amount" inputmode="decimal" autocomplete="off" [value]="amount()" (input)="onAmount($any($event.target).value)" />
            </div>

            <fieldset class="field">
              <legend>{{ 'pay.how' | t }}</legend>
              @for (m of methods; track m.value) {
                <label class="check"><input type="radio" name="method" [value]="m.value" [checked]="method() === m.value" (change)="method.set(m.value)" /> {{ m.label }}</label>
              }
            </fieldset>

            @if (o.testMode) {
              <div class="field">
                <label for="outcome">{{ 'pay.testOutcome' | t }}</label>
                <select id="outcome" (change)="outcome.set($any($event.target).value)">
                  <option value="">{{ 'pay.succeed' | t }}</option><option value="Pending">{{ 'pay.wait' | t }}</option><option value="Failed">{{ 'pay.fail' | t }}</option>
                </select>
              </div>
            }

            <div class="actions">
              <button class="btn" type="button" [disabled]="busy()" (click)="preview(o.settlementToday)">{{ 'pay.preview' | t }}</button>
              <button class="btn primary" type="button" [disabled]="busy()" (click)="pay(o.settlementToday)">{{ 'pay.payAmount' | t: { amount: (shownAmount() | number: '1.2-2') } }}</button>
            </div>
          </section>

          @if (prev(); as p) {
            <section class="card mt" aria-labelledby="prev-title" aria-live="polite">
              <h2 id="prev-title">{{ 'pay.whereGoes' | t: { amount: (p.amount | number: '1.2-2') } }}</h2>
              <table class="table">
                <caption class="sr-only">{{ 'pay.whereGoes' | t: { amount: (p.amount | number: '1.2-2') } }}</caption>
                <thead><tr><th scope="col">{{ 'pay.part' | t }}</th><th scope="col" class="num">{{ 'home.colAmount' | t }}</th></tr></thead>
                <tbody>
                  @for (part of parts(p); track part.label) { <tr><td>{{ part.label }}</td><td class="num">R{{ part.amount | number: '1.2-2' }}</td></tr> }
                  <tr><td>{{ 'pay.feeForPaying' | t }}</td><td class="num">{{ 'pay.noneAdded' | t }}</td></tr>
                  <tr><td><strong>{{ 'pay.totalYouPay' | t }}</strong></td><td class="num"><strong>R{{ p.amount | number: '1.2-2' }}</strong></td></tr>
                </tbody>
              </table>
              <h3>{{ 'pay.whatYouOwe' | t }}</h3>
              <table class="table">
                <caption class="sr-only">{{ 'pay.whatYouOwe' | t }}</caption>
                <thead><tr><th scope="col"><span class="sr-only">{{ 'pay.item' | t }}</span></th><th scope="col" class="num">{{ 'pay.before' | t }}</th><th scope="col" class="num">{{ 'pay.after' | t }}</th></tr></thead>
                <tbody>
                  <tr><td>{{ 'home.costInterest' | t }}</td><td class="num">R{{ p.before.interest | number: '1.2-2' }}</td><td class="num">R{{ p.after.interest | number: '1.2-2' }}</td></tr>
                  <tr><td>{{ 'home.costFees' | t }}</td><td class="num">R{{ p.before.fees | number: '1.2-2' }}</td><td class="num">R{{ p.after.fees | number: '1.2-2' }}</td></tr>
                  <tr><td>{{ 'pay.borrowedAmount' | t }}</td><td class="num">R{{ p.before.principal | number: '1.2-2' }}</td><td class="num">R{{ p.after.principal | number: '1.2-2' }}</td></tr>
                  <tr><td><strong>{{ 'pay.total' | t }}</strong></td><td class="num"><strong>R{{ p.before.total | number: '1.2-2' }}</strong></td><td class="num"><strong>R{{ p.after.total | number: '1.2-2' }}</strong></td></tr>
                </tbody>
              </table>
              @if (p.settles) { <p role="status"><span class="badge good">{{ 'pay.paysOff' | t }}</span> {{ 'pay.paysOffText' | t }} <a [routerLink]="['/loans', o.loanId, 'settle']">{{ 'pay.settleNow' | t }}</a>.</p> }
            </section>
          }
        }

        @if (result(); as r) {
          <section class="card mt" aria-labelledby="res-title" aria-live="polite">
            <h2 id="res-title">{{ 'pay.yourPayment' | t }} <app-badge [value]="r.status" /></h2>
            <p>{{ r.message }}</p>
            <p class="muted">{{ 'pay.reference' | t }} {{ r.reference }}. {{ 'home.colStatus' | t }}: {{ statusText(r.status) }}.</p>
            @if (r.status === 'Succeeded') {
              <table class="table"><tbody>
                @for (part of parts(r); track part.label) { <tr><td>{{ part.label }}</td><td class="num">R{{ part.amount | number: '1.2-2' }}</td></tr> }
              </tbody></table>
            }
          </section>
        }

        <section class="card mt" aria-labelledby="hist-title">
          <h2 id="hist-title">{{ 'pay.myPayments' | t }}</h2>
          @if (history().length === 0) { <div class="empty">{{ 'home.noPayments' | t }}</div> } @else {
            <div class="table-wrap">
              <table class="table">
                <caption class="sr-only">{{ 'pay.myPayments' | t }}</caption>
                <thead><tr><th scope="col">{{ 'home.colDate' | t }}</th><th scope="col">{{ 'home.colHow' | t }}</th><th scope="col" class="num">{{ 'home.colAmount' | t }}</th><th scope="col">{{ 'home.colStatus' | t }}</th><th scope="col" class="num">{{ 'home.costInterest' | t }}</th><th scope="col" class="num">{{ 'home.costFees' | t }}</th><th scope="col" class="num">{{ 'pay.borrowed' | t }}</th></tr></thead>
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

        <p class="mt"><a [routerLink]="['/loans', o.loanId, 'settle']">{{ 'pay.settleLink' | t }}</a> &middot; <a [routerLink]="['/loans', o.loanId]">{{ 'pay.backLoan' | t }}</a></p>
      } @else if (!error()) { <p>{{ 'common.loading' | t }}</p> }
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
