import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { ConsumerPayout, stepsLeft } from '../../core/payments';
import { Badge } from '../../shared/badge';

// 10.8: where the consumer sees whether their loan has been paid out, and what is still to do before it can be.
@Component({
  selector: 'app-payout-status',
  imports: [DatePipe, DecimalPipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header"><h1>Payout of my loan</h1>@if (payout(); as p) { <span class="sub">{{ p.loanNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

      @if (payout(); as p) {
        @if (p.isTest) { <div class="alert info">TEST: no real money is paid out while the system is in test mode.</div> }
        <section class="card" aria-labelledby="head-title">
          <h2 id="head-title">R{{ p.amount | number: '1.2-2' }}</h2>
          <p role="status" aria-live="polite">
            @if (p.status) { <app-badge [value]="p.status" /> }
            {{ p.headline }}
          </p>
          @if (p.paidAt) { <p>Paid on {{ p.paidAt | date: 'mediumDate' }}. Reference {{ p.reference }}.</p> }
          @if (p.status === 'Retrying' && p.nextAttemptAt) { <p>We will try again around {{ p.nextAttemptAt | date: 'short' }}.</p> }
        </section>

        <section class="card mt" aria-labelledby="steps-title">
          <h2 id="steps-title">The steps</h2>
          <ul class="steps">
            @for (s of p.steps; track s.key) {
              <li><span [class]="'badge ' + (s.met ? 'good' : 'warn')">{{ s.met ? 'Done' : 'To do' }}</span> {{ s.message }}</li>
            }
          </ul>
          @if (todo(p.steps).length > 0) {
            <div class="actions">
              <a class="btn primary" routerLink="/account/bank">My bank account</a>
              <a class="btn" [routerLink]="['/loans', p.loanId, 'debit-order']">Debit order</a>
            </div>
          }
        </section>
        <p class="mt"><a [routerLink]="['/loans', p.loanId]">Back to my loan</a></p>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.steps { list-style: none; padding: 0; } .steps li { margin: 8px 0; } .btn { min-height: 44px; }`,
})
export class PayoutStatus implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);

  protected readonly payout = signal<ConsumerPayout | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly todo = stepsLeft;

  ngOnInit(): void {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    this.api.getJson<ConsumerPayout>(`banking/loans/${id}/payout`).subscribe({ next: (p) => this.payout.set(p), error: (e: unknown) => this.error.set(apiError(e)) });
  }
}
