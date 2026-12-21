import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { StuckItem, SupportOverview, SupportSearchRow } from '../../core/models';

// 10.14 The staff support console. Staff look up a customer, see what the customer sees in support terms, and act under their own
// names with a reason. There is no "view as customer" and no sign-in as the customer, and one-time codes are never shown here.
@Component({
  selector: 'app-support-console',
  imports: [DatePipe, FormsModule, RouterLink],
  template: `
    <div class="page">
      <div class="page-header"><h1>Support console</h1><span class="sub">Every view and every action is logged under your name.</span></div>

      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (message()) { <div class="alert success">{{ message() }}</div> }</div>

      <section class="card" aria-labelledby="find-title">
        <h2 id="find-title">Find a customer</h2>
        <form class="toolbar" (ngSubmit)="search()">
          <label for="q" class="sr-only">Name, identity number, email or phone number</label>
          <input id="q" name="q" [(ngModel)]="query" placeholder="Name, identity number, email or phone number" autocomplete="off" />
          <button class="btn primary" type="submit">Search</button>
        </form>
        @if (results(); as rows) {
          @if (rows.length === 0) { <div class="empty">Nobody matched.</div> } @else {
            <div class="table-wrap">
              <table class="table">
                <caption class="sr-only">Customers found</caption>
                <thead><tr><th scope="col">Name</th><th scope="col">Identity number</th><th scope="col">Email</th><th scope="col">Phone</th><th scope="col"><span class="sr-only">Open</span></th></tr></thead>
                <tbody>
                  @for (r of rows; track r.customerId) {
                    <tr><td>{{ r.name }} @if (!r.hasAccount) { <span class="badge">No online account</span> }</td><td>{{ r.idNumber }}</td><td>{{ r.email }}</td><td>{{ r.mobile }}</td>
                      <td><button class="btn sm" type="button" (click)="open(r.customerId)">Open</button></td></tr>
                  }
                </tbody>
              </table>
            </div>
          }
        }
      </section>

      @if (overview(); as o) {
        <section class="card mt" aria-labelledby="who-title">
          <h2 id="who-title">{{ o.name }} <span class="muted">({{ o.idNumber }})</span></h2>
          <dl class="details">
            <dt>Email</dt><dd>{{ o.account.email }} <span class="badge" [class.good]="o.account.emailVerified" [class.warn]="!o.account.emailVerified">{{ o.account.emailVerified ? 'Verified' : 'Not verified' }}</span></dd>
            <dt>Cell phone</dt><dd>{{ o.account.mobile }} <span class="badge" [class.good]="o.account.mobileVerified" [class.warn]="!o.account.mobileVerified">{{ o.account.mobileVerified ? 'Verified' : 'Not verified' }}</span></dd>
            <dt>Sign-in</dt><dd>@if (o.account.locked) { <span class="badge bad">Locked until {{ o.account.lockedUntil | date: 'short' }}</span> } @else { <span class="badge good">Not locked</span> }
              &middot; failed attempts: {{ o.account.failedSignIns }} &middot; last signed in: {{ o.account.lastSignInAt ? (o.account.lastSignInAt | date: 'medium') : 'never' }}</dd>
            <dt>Identity</dt><dd>{{ o.account.identityVerified ? 'Checked: ' + o.account.identityMethod : 'Not checked yet' }}</dd>
            <dt>Languages</dt><dd>Screens: {{ o.account.uiLanguage }} &middot; documents: {{ o.account.documentLanguage }}</dd>
          </dl>
        </section>

        <div class="grid two mt">
          <section class="card" aria-labelledby="apps-title">
            <h2 id="apps-title">Applications and where they are</h2>
            @if (o.applications.length === 0) { <div class="empty">No applications.</div> } @else {
              <table class="table"><caption class="sr-only">Applications</caption>
                <thead><tr><th scope="col">Number</th><th scope="col">Stage</th><th scope="col">Channel</th><th scope="col">Flags</th></tr></thead>
                <tbody>@for (a of o.applications; track a.id) {
                  <tr><td><a [routerLink]="['/applications', a.id]">{{ a.number }}</a></td><td>{{ a.stage }}@if (a.stepName) { <span class="muted"> ({{ a.stepName }})</span> }</td><td>{{ a.channel }}</td>
                    <td>@if (a.openFlags > 0) { <span class="badge warn">{{ a.openFlags }} open</span> } @else { <span class="muted">none</span> }</td></tr>
                }</tbody></table>
            }
          </section>
          <section class="card" aria-labelledby="loans-title">
            <h2 id="loans-title">Loans, bank account and payout</h2>
            @for (l of o.loans; track l.id) { <p><a [routerLink]="['/loans', l.id]">{{ l.number }}</a> <span class="badge">{{ l.status }}</span> R{{ l.principal.toFixed(2) }}</p> } @empty { <p class="muted">No loans.</p> }
            @if (o.bank; as b) {
              <p>{{ b.bank }} {{ b.account }} <span class="badge" [class.good]="b.status === 'Verified'" [class.warn]="b.status !== 'Verified'">{{ b.status }}</span></p>
              @if (b.failureReason) { <p class="muted">{{ b.failureReason }}</p> }
              @if (b.payout) { <p class="muted">Payouts: {{ b.payout }}</p> }
            } @else { <p class="muted">No bank account.</p> }
          </section>
          <section class="card" aria-labelledby="docs-title">
            <h2 id="docs-title">Documents</h2>
            @for (d of o.documents; track d.id) { <p>{{ d.type }}: {{ d.fileName }} <span class="badge">{{ d.status }}</span> @if (d.openFlags > 0) { <span class="badge warn">{{ d.openFlags }} flag(s)</span> }</p> } @empty { <p class="muted">No documents.</p> }
          </section>
          <section class="card" aria-labelledby="flags-title">
            <h2 id="flags-title">Fraud, document and duplicate flags</h2>
            @for (f of o.flags; track f.kind + f.id) {
              <p><span class="badge" [class.warn]="f.status === 'Open'">{{ f.kind }}: {{ f.status }}</span> {{ f.code }} &mdash; {{ f.detail }} @if (f.hasCorrection) { <span class="badge good">customer sent a note</span> }</p>
            } @empty { <p class="muted">None.</p> }
            <p class="muted">Review them on the <a routerLink="/fraud">flag queue</a>. Duplicates are reviewed by compliance.</p>
          </section>
          <section class="card" aria-labelledby="msg-title">
            <h2 id="msg-title">Message history (times only)</h2>
            <div class="table-wrap"><table class="table"><caption class="sr-only">Messages sent to the customer</caption>
              <thead><tr><th scope="col">Kind</th><th scope="col">Channel</th><th scope="col">Status</th><th scope="col">Sent</th><th scope="col">Read</th></tr></thead>
              <tbody>@for (m of o.messages; track m.createdAt + m.kind) { <tr><td>{{ m.kind }}</td><td>{{ m.channel }}</td><td>{{ m.status }}</td><td>{{ m.sentAt | date: 'short' }}</td><td>{{ m.readAt ? (m.readAt | date: 'short') : '-' }}</td></tr> }</tbody></table></div>
          </section>
          <section class="card" aria-labelledby="req-title">
            <h2 id="req-title">Requests</h2>
            @for (r of o.requests; track r.kind + r.id) { <p>{{ r.title }} <span class="muted">{{ r.reference }}</span> <span class="badge" [class.bad]="r.overdue">{{ r.status }}</span></p> } @empty { <p class="muted">No requests.</p> }
          </section>
        </div>

        <section class="card mt" aria-labelledby="act-title">
          <h2 id="act-title">Actions</h2>
          <p class="muted">Each action needs a reason (at least 10 characters). The customer's codes are sent to the customer and are never shown here. You cannot sign in as the customer.</p>
          <div class="field"><label for="reason">Reason (what the customer asked for and how you checked who they are)</label><input id="reason" name="reason" [(ngModel)]="reason" /></div>
          <div class="actions">
            <button class="btn" type="button" [disabled]="busy() || !o.account.locked" (click)="act('unlock', {})">Unlock the account</button>
            <button class="btn" type="button" [disabled]="busy() || o.account.mobileVerified" (click)="act('resend-verification', { mobile: true })">Resend cell phone code</button>
            <button class="btn" type="button" [disabled]="busy() || o.account.emailVerified" (click)="act('resend-verification', { mobile: false })">Resend email code</button>
            <button class="btn" type="button" [disabled]="busy()" (click)="act('recovery-code', {})">Send a password recovery code</button>
          </div>
          @if (auth.hasRole('Administrator', 'CreditOfficer')) {
            <div class="row mt">
              <label for="idmethod" class="sr-only">How the identity was checked</label>
              <input id="idmethod" name="idmethod" [(ngModel)]="idMethod" placeholder="How you checked the identity" class="grow" />
              <button class="btn" type="button" [disabled]="busy()" (click)="act('confirm-identity', { method: idMethod })">Confirm identity manually</button>
            </div>
          }

          <h3>Add a note</h3>
          <div class="row">
            <label for="note" class="sr-only">Note</label>
            <input id="note" name="note" [(ngModel)]="note" placeholder="Note about this call or email" class="grow" />
            <button class="btn" type="button" [disabled]="busy()" (click)="act('notes', { text: note }, true)">Add the note</button>
          </div>
          @for (n of o.notes; track n.id) { <p class="muted">{{ n.createdAt | date: 'short' }} &middot; {{ n.author }}: {{ n.text }}</p> }

          <h3>Make a request for the customer</h3>
          <p class="muted">Only after the customer has said they want it.</p>
          <div class="row">
            <label for="kind" class="sr-only">Kind of request</label>
            <select id="kind" name="kind" [(ngModel)]="kind">
              <option value="balance">Balance statement</option><option value="settlement">Settlement statement</option><option value="complaint">Complaint</option><option value="information">Copy of their information</option>
            </select>
            @if (kind === 'balance' || kind === 'settlement') {
              <label for="loan" class="sr-only">Loan</label>
              <select id="loan" name="loan" [(ngModel)]="loanId">@for (l of o.loans; track l.id) { <option [ngValue]="l.id">{{ l.number }}</option> }</select>
            }
            @if (kind === 'complaint') { <label for="desc" class="sr-only">What the complaint is about</label><input id="desc" name="desc" [(ngModel)]="description" placeholder="What the complaint is about" class="grow" /> }
            <label class="check"><input type="checkbox" name="confirmed" [(ngModel)]="confirmed" /> The customer asked for this</label>
            <button class="btn" type="button" [disabled]="busy()" (click)="makeRequest()">Make the request</button>
          </div>
          <p class="muted mt">To let a customer apply again sooner, use <strong>reapplication waiver</strong> on the customer's page. Duplicate records are reviewed by compliance.</p>
        </section>
      }

      <section class="card mt" aria-labelledby="stuck-title">
        <h2 id="stuck-title">Customers who are stuck</h2>
        <form class="toolbar" (ngSubmit)="loadStuck()">
          <label for="uv">Not verified for more than (days)</label><input id="uv" name="uv" type="number" min="0" [(ngModel)]="unverifiedDays" />
          <label for="di">Draft idle for more than (days)</label><input id="di" name="di" type="number" min="0" [(ngModel)]="draftIdleDays" />
          <button class="btn" type="submit">Refresh</button>
        </form>
        @if (stuck().length === 0) { <div class="empty">Nobody is stuck at the moment.</div> } @else {
          <table class="table"><caption class="sr-only">Customers who are stuck</caption>
            <thead><tr><th scope="col">Why</th><th scope="col">Customer</th><th scope="col">Detail</th><th scope="col">Since</th><th scope="col"><span class="sr-only">Open</span></th></tr></thead>
            <tbody>@for (s of stuck(); track s.kind + s.customerId + (s.applicationNumber ?? '')) {
              <tr><td><span class="badge warn">{{ kindLabel(s.kind) }}</span></td><td>{{ s.customer }}</td><td>{{ s.detail }}@if (s.applicationNumber) { ({{ s.applicationNumber }}) }</td><td>{{ s.since | date: 'mediumDate' }}</td>
                <td><button class="btn sm" type="button" (click)="open(s.customerId)">Open</button></td></tr>
            }</tbody></table>
        }
      </section>
    </div>
  `,
})
export class SupportConsole implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected query = '';
  protected reason = '';
  protected idMethod = '';
  protected note = '';
  protected kind = 'balance';
  protected loanId: number | null = null;
  protected description = '';
  protected confirmed = false;
  protected unverifiedDays: number | null = null;
  protected draftIdleDays: number | null = null;

  protected readonly results = signal<SupportSearchRow[] | null>(null);
  protected readonly overview = signal<SupportOverview | null>(null);
  protected readonly stuck = signal<StuckItem[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.loadStuck();
  }

  protected kindLabel(kind: StuckItem['kind']): string {
    return { Unverified: 'Not verified', DraftIdle: 'Draft idle', ReferralLate: 'Referral late' }[kind];
  }

  protected search(): void {
    this.error.set(null);
    this.api.getJson<SupportSearchRow[]>('support/search', { q: this.query }).subscribe({
      next: (r) => this.results.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected open(customerId: number): void {
    this.error.set(null);
    this.message.set(null);
    this.api.getJson<SupportOverview>(`support/customers/${customerId}`).subscribe({
      next: (o) => { this.overview.set(o); this.loanId = o.loans[0]?.id ?? null; },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected loadStuck(): void {
    this.api.getJson<StuckItem[]>('support/stuck', { unverifiedDays: this.unverifiedDays, draftIdleDays: this.draftIdleDays }).subscribe({
      next: (r) => this.stuck.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected act(path: string, body: Record<string, unknown>, isNote = false): void {
    const o = this.overview();
    if (!o) return;
    this.run(this.api.postJson<{ message?: string }>(`support/customers/${o.customerId}/${path}`, { ...body, reason: this.reason }), isNote ? 'The note is saved.' : null, o.customerId);
  }

  protected makeRequest(): void {
    const o = this.overview();
    if (!o) return;
    const body = { kind: this.kind, loanId: this.kind === 'balance' || this.kind === 'settlement' ? this.loanId : null, category: 'Service', description: this.description, consumerConfirmed: this.confirmed, reason: this.reason };
    this.run(this.api.postJson<{ message?: string }>(`support/customers/${o.customerId}/requests`, body), 'The request is made and the customer has been told in writing.', o.customerId);
  }

  private run(call: ReturnType<Api['postJson']>, ok: string | null, customerId: number): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: (r) => { this.busy.set(false); this.message.set(ok ?? (r as { message?: string }).message ?? 'Done.'); this.open(customerId); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
