import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { PayoutStatus, StaffPayout } from '../../core/payments';
import { Badge } from '../../shared/badge';

const STATUSES: (PayoutStatus | '')[] = ['', 'Pending', 'Retrying', 'Failed', 'Paid'];

// 10.8: staff see every payout, why one failed, and can try a failed one again. Paying a loan out is automatic once all
// the steps are done; staff never choose the account.
@Component({
  selector: 'app-payouts',
  imports: [DatePipe, DecimalPipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Payouts</h1>
        <span class="sub">Loans paid out to consumers</span>
        <span class="spacer"></span>
        <label for="status" class="muted">Show</label>
        <select id="status" (change)="filter.set($any($event.target).value); load()">
          @for (s of statuses; track s) { <option [value]="s">{{ s || 'All' }}</option> }
        </select>
      </div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }

      <div class="card table-wrap">
        @if (rows().length === 0) { <div class="empty">No payouts.</div> } @else {
          <table class="table">
            <thead><tr><th>Loan</th><th>Consumer</th><th class="num">Amount</th><th>Account</th><th>Status</th><th class="num">Tries</th><th>Next try</th><th>Why it failed</th><th></th></tr></thead>
            <tbody>
              @for (p of rows(); track p.id) {
                <tr>
                  <td><a [routerLink]="['/loans', p.loanId]">{{ p.loanNumber }}</a>@if (p.isTest) { <span class="badge warn">TEST</span> }</td>
                  <td>{{ p.customer }}</td>
                  <td class="num">R{{ p.amount | number: '1.2-2' }}</td>
                  <td>{{ p.accountMasked }}</td>
                  <td><app-badge [value]="p.status" /></td>
                  <td class="num">{{ p.attempts }} of {{ p.maxAttempts }}</td>
                  <td class="nowrap">{{ p.nextAttemptAt ? (p.nextAttemptAt | date: 'short') : '' }}</td>
                  <td>{{ p.failureReason }}</td>
                  <td>
                    @if (p.status !== 'Paid') { <button class="btn" type="button" [disabled]="busy()" (click)="retry(p)">Try again</button> }
                    @else { <span class="muted">Paid {{ p.paidAt | date: 'short' }}</span> }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
      <p class="muted mt">A failed payout also appears in the staff task list. Only Finance can try one again.</p>
    </div>
  `,
  styles: `.btn { min-height: 44px; } select { min-height: 44px; }`,
})
export class Payouts implements OnInit {
  private readonly api = inject(Api);

  protected readonly statuses = STATUSES;
  protected readonly filter = signal<string>('');
  protected readonly rows = signal<StaffPayout[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.api.getJson<StaffPayout[]>('payouts', this.filter() ? { status: this.filter() } : {}).subscribe({ next: (r) => this.rows.set(r), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected retry(p: StaffPayout): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.postJson<StaffPayout>(`payouts/${p.id}/retry`).subscribe({
      next: (r) => { this.busy.set(false); this.message.set(`${r.loanNumber}: ${r.status}.`); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
