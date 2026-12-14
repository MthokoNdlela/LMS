import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { Customer, Loan, LoanApplication } from '../../core/models';
import { Badge } from '../../shared/badge';

// What an Applicant sees after signing in: their own profile, applications and loans only.
@Component({
  selector: 'app-applicant-home',
  imports: [RouterLink, DecimalPipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>My account</h1>
        <span class="spacer"></span>
        @if (customer()) { <a class="btn primary" routerLink="/applications/new">Apply for a loan</a> }
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }

      @if (!loading() && !customer()) {
        <div class="card">
          <h2>Complete your profile</h2>
          <p class="muted">Before you can apply for a loan we need your personal details and contact information.</p>
          <div class="actions"><a class="btn primary" routerLink="/customers/new">Create my profile</a></div>
        </div>
      }

      @if (customer(); as c) {
        <div class="card">
          <h2>{{ c.firstName }} {{ c.lastName }}</h2>
          <p class="muted">{{ c.email }}</p>
          <div class="actions">
            <a class="btn" [routerLink]="['/customers', c.id]">My profile and documents</a>
          </div>
        </div>

        <div class="grid two">
          <div class="card">
            <h2>My applications</h2>
            @if (applications().length === 0) {
              <div class="empty">You have not applied for a loan yet.</div>
            } @else {
              <table class="table">
                <thead><tr><th>Number</th><th class="num">Amount</th><th>Status</th></tr></thead>
                <tbody>
                  @for (a of applications(); track a.id) {
                    <tr>
                      <td><a [routerLink]="['/applications', a.id]">{{ a.applicationNumber }}</a></td>
                      <td class="num">{{ a.requestedAmount | number: '1.2-2' }}</td>
                      <td><app-badge [value]="a.status" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>

          <div class="card">
            <h2>My loans</h2>
            @if (loans().length === 0) {
              <div class="empty">You have no loans yet.</div>
            } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th class="num">Still owed</th><th class="num">Arrears</th><th>Status</th></tr></thead>
                <tbody>
                  @for (l of loans(); track l.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', l.id]">{{ l.loanNumber }}</a></td>
                      <td class="num">{{ l.totalOutstanding | number: '1.2-2' }}</td>
                      <td class="num">{{ l.arrearsAmount > 0 ? (l.arrearsAmount | number: '1.2-2') : '-' }}</td>
                      <td><app-badge [value]="l.status" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        </div>
      }
    </div>
  `,
})
export class ApplicantHome {
  private readonly api = inject(Api);

  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly customer = signal<Customer | null>(null);
  protected readonly applications = signal<LoanApplication[]>([]);
  protected readonly loans = signal<Loan[]>([]);

  constructor() {
    forkJoin({ customers: this.api.customers(), applications: this.api.applications(), loans: this.api.loans() }).subscribe({
      next: (data) => {
        this.customer.set(data.customers[0] ?? null);
        this.applications.set(data.applications);
        this.loans.set(data.loans);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.loading.set(false);
      },
    });
  }
}
