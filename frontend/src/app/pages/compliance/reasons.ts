import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize } from '../../core/format';
import { ReasonReport, ReasonRequest } from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-reasons',
  imports: [DatePipe, RouterLink, ReactiveFormsModule, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Requests for reasons</h1>
        <span class="sub">The consumer is told in writing the main reason a loan was refused. Each request has a deadline.</span>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      @if (report(); as r) {
        <div class="stats">
          <div class="stat"><div class="label">Requests</div><div class="value">{{ r.total }}</div></div>
          <div class="stat"><div class="label">Open</div><div class="value">{{ r.open }}</div></div>
          <div class="stat" [class.bad]="r.overdue > 0"><div class="label">Overdue</div><div class="value">{{ r.overdue }}</div></div>
          <div class="stat"><div class="label">Average days to answer</div><div class="value">{{ r.averageDaysTaken ?? '—' }}</div></div>
        </div>
      }

      <div class="card table-wrap">
        @if (requests().length === 0) {
          <div class="empty">{{ loading() ? 'Loading…' : 'No requests.' }}</div>
        } @else {
          <table class="table">
            <thead><tr><th>Application</th><th>Asked</th><th>Due</th><th>Main reason</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (r of requests(); track r.id) {
                <tr [class.overdue]="r.overdue">
                  <td><a [routerLink]="['/applications', r.loanApplicationId]">{{ r.applicationNumber }}</a><div class="muted">{{ r.customerName }}</div></td>
                  <td class="nowrap">{{ r.requestedAt | date: 'mediumDate' }}<div class="muted">{{ r.requestedVia }}</div></td>
                  <td class="nowrap">{{ r.dueOn }}
                    @if (r.overdue) { <div><span class="badge bad">Overdue</span></div> } @else if (r.dueSoon) { <div><span class="badge warn">Due soon</span></div> }</td>
                  <td>{{ r.plainReason }}<div class="muted">{{ label(r.dominantReasonCode) }}</div></td>
                  <td><app-badge [value]="r.status" /></td>
                  <td class="right nowrap">
                    @if (auth.hasRole('Administrator', 'CreditOfficer')) {
                      @if (r.status !== 'Delivered') {
                        <button class="btn sm" type="button" [disabled]="busy()" (click)="letter(r)">{{ r.status === 'Open' ? 'Make the letter' : 'Make it again' }}</button>
                      }
                      @if (r.status === 'LetterReady') {
                        <button class="btn sm good" type="button" [disabled]="busy()" (click)="deliver(r)">Send it</button>
                      }
                    }
                    @if (r.letterText) { <button class="btn sm" type="button" (click)="open.set(open() === r.id ? null : r.id)">Read</button> }
                  </td>
                </tr>
                @if (open() === r.id) {
                  <tr>
                    <td colspan="6">
                      <pre class="document">{{ r.letterText }}</pre>
                      @if (r.deliveredAt) { <p class="muted">Delivered {{ r.deliveredAt | date: 'medium' }} via {{ r.deliveredVia }}. Proof: {{ r.deliveryProof }}</p> }
                    </td>
                  </tr>
                }
              }
            </tbody>
          </table>
        }
      </div>

      <div class="card mt">
        <h2>If it was delivered another way</h2>
        <p class="muted">Type the proof (for example a signed hand-over) and then press "Send it" to record it. Leave it empty to send through the consumer's chosen channel.</p>
        <input class="grow" style="width: 100%" [formControl]="proof" placeholder="Proof of delivery" />
      </div>
    </div>
  `,
})
export class ReasonsPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly requests = signal<ReasonRequest[]>([]);
  protected readonly report = signal<ReasonReport | null>(null);
  protected readonly open = signal<number | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly proof = new FormControl('', { nonNullable: true });

  ngOnInit(): void {
    this.load();
  }

  protected label(code: string | null): string {
    return humanize(code);
  }

  protected letter(r: ReasonRequest): void {
    this.run(this.api.generateReasonLetter(r.id), 'The letter is ready to read and send.', r.id);
  }

  protected deliver(r: ReasonRequest): void {
    const proof = this.proof.value.trim() || null;
    this.run(this.api.deliverReasonLetter(r.id, proof, null), 'Delivered, and the proof is recorded.');
    this.proof.reset('');
  }

  private run(call: { subscribe: (o: { next: () => void; error: (e: unknown) => void }) => unknown }, done: string, openId?: number): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set(done);
        if (openId) this.open.set(openId);
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  private load(): void {
    forkJoin({ requests: this.api.reasonQueue(), report: this.api.reasonReport() }).subscribe({
      next: (d) => {
        this.requests.set(d.requests);
        this.report.set(d.report);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.loading.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
