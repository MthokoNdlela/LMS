import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { today } from '../../core/format';
import {
  AuthorisationView, BalanceRequestView, ChangeView, DefaultNoticeView, DisputeView, EligibilityView, LedgerView, PrescriptionInfo,
  SettlementQuoteView, StateChangeView, StatementDetail, StatementSummary, TermVersionView,
} from '../../core/models';
import { Badge } from '../../shared/badge';

type Tab = 'ledger' | 'statements' | 'settlement' | 'disputes' | 'debit' | 'changes' | 'collections';

@Component({
  selector: 'app-loan-servicing',
  imports: [DatePipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Account servicing</h1>
        <a class="btn" [routerLink]="['/loans', id]">Back to loan</a>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      <div class="tabs">
        @for (t of tabs(); track t.key) {
          <button type="button" class="btn sm" [class.primary]="tab() === t.key" (click)="select(t.key)">{{ t.label }}</button>
        }
      </div>

      @switch (tab()) {
        @case ('ledger') {
          @if (ledger(); as l) {
            <div class="stats">
              <div class="stat"><div class="label">Balance owed</div><div class="value">R{{ rand(l.balanceCents) }}</div></div>
              <div class="stat" [class.bad]="l.firstBrokenEntry !== null">
                <div class="label">Ledger integrity</div>
                <div class="value">{{ l.firstBrokenEntry === null ? 'Intact' : 'Broken at entry ' + l.firstBrokenEntry }}</div>
              </div>
            </div>
            <div class="card table-wrap">
              <table class="table">
                <thead><tr><th>Value date</th><th>Entry</th><th>Reference</th><th class="num">Debit</th><th class="num">Credit</th></tr></thead>
                <tbody>
                  @for (e of l.entries; track e.id) {
                    <tr>
                      <td class="nowrap">{{ e.valueDate }}</td>
                      <td>{{ e.type }} @if (e.reversesEntryId) { <span class="badge warn">reverses {{ e.reversesEntryId }}</span> }</td>
                      <td class="muted">{{ e.reference }}</td>
                      <td class="num">{{ e.direction === 'Debit' ? rand(e.amountCents) : '' }}</td>
                      <td class="num">{{ e.direction === 'Credit' ? rand(e.amountCents) : '' }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <p class="muted">Entries are never changed or deleted. A correction is a new entry that reverses an earlier one.</p>
          } @else { <div class="empty">Loading...</div> }
        }

        @case ('statements') {
          <div class="card">
            <h2>Statements</h2>
            @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance')) {
              <div class="row">
                <input #from type="date" [value]="startOfMonth()" />
                <input #to type="date" [value]="todayValue" />
                <button class="btn primary" type="button" [disabled]="busy()" (click)="makeStatement(from.value, to.value)">Issue statement</button>
              </div>
            }
            <div class="table-wrap mt">
              @if (statements().length === 0) { <div class="empty">No statements yet.</div> } @else {
                <table class="table">
                  <thead><tr><th>Number</th><th>Period</th><th class="num">Closing</th><th class="num">Arrears</th><th>Delivered</th><th></th></tr></thead>
                  <tbody>
                    @for (s of statements(); track s.id) {
                      <tr>
                        <td>{{ s.statementNumber }} @if (s.isDuplicate) { <span class="badge neutral">Duplicate</span> }</td>
                        <td class="nowrap">{{ s.periodStart }} to {{ s.periodEnd }}</td>
                        <td class="num">R{{ rand(s.closingCents) }}</td>
                        <td class="num">R{{ s.arrearsAmount.toFixed(2) }}</td>
                        <td>{{ s.deliveredAt ? (s.deliveredAt | date: 'mediumDate') : 'Not yet' }}</td>
                        <td class="right"><button class="btn sm" type="button" (click)="readStatement(s.id)">Read</button></td>
                      </tr>
                    }
                  </tbody>
                </table>
              }
            </div>
            @if (statement(); as st) { <pre class="document mt">{{ st.text }}</pre> }
          </div>

          <div class="card mt">
            <h2>Balance and arrears statement</h2>
            <p class="muted">Due within 10 business days (20 when more than a year of data is asked for). A second request within three months is not required unless staff override.</p>
            <div class="row">
              <select #ch><option>Email</option><option>Phone</option><option>Post</option><option>InPerson</option><option>Website</option></select>
              <input #note placeholder="Call note (needed for phone)" style="min-width: 260px" />
              <button class="btn primary" type="button" [disabled]="busy()" (click)="requestBalance(ch.value, note.value)">Request</button>
            </div>
            @if (balances().length > 0) {
              <table class="table mt">
                <thead><tr><th>Asked</th><th>Via</th><th>Due</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (b of balances(); track b.id) {
                    <tr>
                      <td>{{ b.requestedAt | date: 'medium' }}</td><td>{{ b.channel }}{{ b.oral ? ' (oral)' : '' }}</td><td>{{ b.dueOn }}</td>
                      <td><app-badge [value]="b.status" /> @if (b.note) { <div class="muted">{{ b.note }}</div> }</td>
                      <td class="right">
                        @if (b.status === 'Open' && auth.hasRole('Administrator', 'CollectionsAgent', 'Finance')) {
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="deliverBalance(b.id)">Deliver</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>

          @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance')) {
            <div class="card mt">
              <h2>How often statements are sent</h2>
              <p class="muted">Monthly unless the consumer agreed in writing to a longer gap. Never more than three months.</p>
              <div class="row">
                <select #iv><option value="1">Every month</option><option value="2">Every 2 months</option><option value="3">Every 3 months</option></select>
                <input #agreed type="date" [value]="todayValue" />
                <button class="btn" type="button" [disabled]="busy()" (click)="setInterval(iv.value, agreed.value)">Save</button>
              </div>
            </div>
          }
        }

        @case ('settlement') {
          <div class="card">
            <h2>Settlement statements</h2>
            <p class="muted">The figure is locked for five business days from when it is delivered. Paying it inside that time settles the loan.</p>
            <button class="btn primary" type="button" [disabled]="busy()" (click)="quote()">Ask for a settlement figure</button>
            @if (quotes().length > 0) {
              <table class="table mt">
                <thead><tr><th>Number</th><th>As at</th><th class="num">Total</th><th>Locked until</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (q of quotes(); track q.id) {
                    <tr>
                      <td>{{ q.quoteNumber }}</td><td>{{ q.settlementDate }}</td><td class="num">R{{ rand(q.totalCents) }}</td>
                      <td>{{ q.validUntil ?? 'Not delivered' }}</td><td><app-badge [value]="q.status" /></td>
                      <td class="right nowrap">
                        <button class="btn sm" type="button" (click)="quoteText.set(quoteText() === q.text ? null : q.text)">Read</button>
                        @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance') && q.status === 'Open') {
                          @if (!q.deliveredAt) { <button class="btn sm good" type="button" [disabled]="busy()" (click)="deliverQuote(q.id)">Deliver</button> }
                          @else { <button class="btn sm good" type="button" [disabled]="busy()" (click)="payQuote(q.id)">Record payment of this figure</button> }
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
            @if (quoteText(); as t) { <pre class="document mt">{{ t }}</pre> }
          </div>
        }

        @case ('disputes') {
          <div class="card">
            <h2>Dispute an entry</h2>
            <p class="muted">While a dispute is open, the debit order is held and enforcement cannot start. We answer in writing.</p>
            <div class="row">
              <input #why placeholder="What is wrong and why" style="min-width: 320px" />
              <input #amt type="number" min="0" step="0.01" placeholder="Amount (R)" />
              <button class="btn primary" type="button" [disabled]="busy()" (click)="dispute(why.value, amt.value)">Raise a dispute</button>
            </div>
          </div>
          <div class="card table-wrap mt">
            @if (disputes().length === 0) { <div class="empty">No disputes.</div> } @else {
              <table class="table">
                <thead><tr><th>Number</th><th>Received</th><th>Reasons</th><th>Answer due</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (d of disputes(); track d.id) {
                    <tr>
                      <td>{{ d.disputeNumber }}</td><td>{{ d.receivedOn }}</td><td>{{ d.reasons }}</td><td>{{ d.responseDue }}</td>
                      <td><app-badge [value]="d.status" /> @if (d.responseText) { <div class="muted">{{ d.responseText }}</div> }</td>
                      <td class="right nowrap">
                        @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance') && d.status !== 'Closed') {
                          @if (!d.answeredAt) {
                            <input #ans placeholder="Written answer" />
                            <button class="btn sm" type="button" [disabled]="busy()" (click)="answer(d.id, ans.value, false)">Entry correct</button>
                            <button class="btn sm" type="button" [disabled]="busy()" (click)="answer(d.id, ans.value, true)">Entry wrong</button>
                          } @else {
                            <button class="btn sm good" type="button" [disabled]="busy()" (click)="closeDispute(d.id)">Close</button>
                          }
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('debit') {
          <div class="card table-wrap">
            <h2>Debit order authorities</h2>
            <p class="muted">Collections only go out when the Form 27 notice was sent, the authority is in writing, and the amount and date fit what the consumer agreed.</p>
            @if (authorities().length === 0) { <div class="empty">No debit order authority.</div> } @else {
              <table class="table">
                <thead><tr><th>Bank</th><th>Account</th><th class="num">Most per debit</th><th>Days</th><th>In writing</th><th>Form 27</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (a of authorities(); track a.id) {
                    <tr>
                      <td>{{ a.bankName }}</td><td>{{ a.accountMasked }}<div class="muted">{{ a.accountHolder }}</div></td>
                      <td class="num">R{{ a.maxAmount.toFixed(2) }}</td><td>{{ a.permittedDays || 'On or after due date' }}</td>
                      <td>{{ a.reducedToWritingOn ?? 'No' }}</td><td>{{ a.form27SentAt ? (a.form27SentAt | date: 'mediumDate') : 'Not sent' }}</td>
                      <td><app-badge [value]="a.status" /></td>
                      <td class="right nowrap">
                        @if (a.status === 'Active') {
                          @if (!a.reducedToWritingOn) { <button class="btn sm" type="button" [disabled]="busy()" (click)="inWriting(a.id)">Mark in writing</button> }
                          @if (!a.form27SentAt) { <button class="btn sm good" type="button" [disabled]="busy()" (click)="form27(a.id)">Send Form 27</button> }
                          <button class="btn sm danger" type="button" [disabled]="busy()" (click)="cancelAuthority(a.id)">Cancel</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance')) {
            <div class="card mt">
              <h2>New authority</h2>
              <div class="form-grid">
                <div class="field"><label>Bank</label><input #bank /></div>
                <div class="field"><label>Account holder</label><input #holder /></div>
                <div class="field"><label>Account number</label><input #acct autocomplete="off" /><span class="hint">Only the last four digits are kept.</span></div>
                <div class="field"><label>Most per debit (R)</label><input #max type="number" min="1" step="0.01" /></div>
                <div class="field"><label>Days of the month (e.g. 25,26,27) or blank</label><input #days /></div>
                <div class="field"><label>How the consumer agreed</label><input #agreedHow /></div>
              </div>
              <div class="row mt">
                <button class="btn primary" type="button" [disabled]="busy()" (click)="authorise(bank.value, holder.value, acct.value, max.value, days.value, agreedHow.value)">Save authority</button>
              </div>
            </div>
          }
        }

        @case ('changes') {
          <div class="card table-wrap">
            <h2>Changes to the agreement</h2>
            <p class="muted">A fixed rate or fee cannot go up without the consumer's agreement. A permitted change needs written notice first.</p>
            @if (changes().length === 0) { <div class="empty">No changes.</div> } @else {
              <table class="table">
                <thead><tr><th>What</th><th>From</th><th>To</th><th>Kind</th><th>Status</th><th>Effective</th><th></th></tr></thead>
                <tbody>
                  @for (c of changes(); track c.id) {
                    <tr>
                      <td>{{ c.description }}<div class="muted">{{ c.subject }}</div></td><td>{{ c.oldValue }}</td><td>{{ c.newValue }}</td><td>{{ c.kind }}</td>
                      <td><app-badge [value]="c.status" /> @if (c.blockedReason) { <div class="muted">{{ c.blockedReason }}</div> }</td>
                      <td>{{ c.effectiveOn ?? c.earliestEffective ?? '' }}</td>
                      <td class="right nowrap">
                        @if (c.status === 'NoticeScheduled') {
                          @if (!c.earliestEffective) { <button class="btn sm" type="button" [disabled]="busy()" (click)="changeStep(c.id, 'notice')">Send notice</button> }
                          @else { <button class="btn sm good" type="button" [disabled]="busy()" (click)="changeStep(c.id, 'apply')">Apply</button> }
                        }
                        @if (c.status === 'AwaitingSignature') { <button class="btn sm" type="button" [disabled]="busy()" (click)="changeStep(c.id, 'sign')">Signed</button> }
                        @if (c.status === 'Signed') { <button class="btn sm good" type="button" [disabled]="busy()" (click)="changeStep(c.id, 'apply')">Apply</button> }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          <div class="card mt">
            <h2>Ask for a change</h2>
            <div class="row">
              <select #subject><option value="InterestRate">Monthly interest rate</option><option value="ServiceFee">Monthly service fee</option></select>
              <input #newValue type="number" step="0.01" placeholder="New value" />
              <input #desc placeholder="Why" style="min-width: 220px" />
              <label><input #agreed type="checkbox" /> Consumer agreed</label>
              <label><input #variable type="checkbox" /> Variable rate loan</label>
              <button class="btn primary" type="button" [disabled]="busy()" (click)="requestChange(subject.value, newValue.value, desc.value, agreed.checked, variable.checked)">Request</button>
            </div>
          </div>
          @if (versions().length > 0) {
            <div class="card mt table-wrap">
              <h2>Versions of the terms</h2>
              <table class="table">
                <thead><tr><th>Version</th><th>From</th><th>Source</th><th class="num">Monthly rate %</th><th class="num">Service fee</th></tr></thead>
                <tbody>
                  @for (v of versions(); track v.version) {
                    <tr><td>{{ v.version }}</td><td>{{ v.effectiveFrom }}</td><td>{{ v.source }}</td><td class="num">{{ v.monthlyRatePercent }}</td><td class="num">{{ v.monthlyServiceFee }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
          }
        }

        @case ('collections') {
          <div class="card">
            <h2>Enforcement check</h2>
            @if (eligibility(); as e) {
              <p>
                <app-badge [value]="e.eligible ? 'Approved' : 'Blocked'" />
                {{ e.eligible ? 'Enforcement may start.' : 'Enforcement is not allowed yet.' }}
                <span class="muted"> {{ e.businessDaysInDefault }} business days in default.</span>
              </p>
              @if (e.reasons.length > 0) { <ul>@for (r of e.reasons; track r) { <li>{{ r }}</li> }</ul> }
              @if (auth.hasRole('Administrator', 'CollectionsAgent')) {
                <button class="btn danger" type="button" [disabled]="busy() || !e.eligible" (click)="enforce()">Start enforcement</button>
              }
            }
          </div>

          <div class="card mt">
            <h2>Default notices (section 129)</h2>
            @if (auth.hasRole('Administrator', 'CollectionsAgent')) {
              <div class="row">
                <select #method><option value="RegisteredMail">Registered mail</option><option value="PersonalDelivery">Personal delivery</option></select>
                <input #location placeholder="Place of delivery (personal delivery)" style="min-width: 260px" />
                <button class="btn" type="button" [disabled]="busy()" (click)="noticePreference(method.value, location.value)">Record consumer's choice</button>
                <button class="btn primary" type="button" [disabled]="busy()" (click)="createNotice()">Create default notice</button>
              </div>
            }
            @for (n of notices(); track n.id) {
              <div class="card mt">
                <strong>Notice {{ n.id }}</strong> <app-badge [value]="n.method" />
                <span class="muted"> created {{ n.createdAt | date: 'medium' }}. Delivered: {{ n.deliveredOn ?? 'no proof yet' }}</span>
                <pre class="document mt">{{ n.text }}</pre>
                @if (!n.deliveredOn && auth.hasRole('Administrator', 'CollectionsAgent')) {
                  <div class="row">
                    @if (n.method === 'RegisteredMail') {
                      <input #track placeholder="Tracking number" /><input #post placeholder="Post office confirmation" />
                      <input #d1 type="date" [value]="todayValue" />
                      <button class="btn sm good" type="button" [disabled]="busy()" (click)="proof(n.id, track.value, post.value, '', '', d1.value)">Record proof</button>
                    } @else {
                      <input #who placeholder="Adult who received it" /><input #mark placeholder="Signature or mark" />
                      <input #d2 type="date" [value]="todayValue" />
                      <button class="btn sm good" type="button" [disabled]="busy()" (click)="proof(n.id, '', '', who.value, mark.value, d2.value)">Record proof</button>
                    }
                  </div>
                }
              </div>
            }
          </div>

          <div class="grid two mt">
            <div class="card table-wrap">
              <h2>Loan state history</h2>
              <table class="table">
                <thead><tr><th>When</th><th>From</th><th>To</th><th>By</th><th>Why</th></tr></thead>
                <tbody>
                  @for (h of history(); track h.id) {
                    <tr><td class="nowrap">{{ h.at | date: 'medium' }}</td><td>{{ h.from }}</td><td>{{ h.to }}</td><td>{{ h.actor }}</td><td>{{ h.reason }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
            <div class="card">
              <h2>Prescription</h2>
              @if (prescription(); as p) {
                <p>
                  <app-badge [value]="p.view.status" />
                  @if (p.view.date) { Prescribes on <strong>{{ p.view.date }}</strong> ({{ p.view.years }} years, restarted by each interrupting event). }
                  @else { Not running because the loan is not in default. }
                </p>
                @for (ev of p.events; track ev.id) { <div class="muted">{{ ev.date }} {{ ev.type }} {{ ev.note }}</div> }
              }
            </div>
          </div>
        }
      }
    </div>
  `,
})
export class LoanServicing implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);
  protected readonly auth = inject(AuthService);

  protected readonly id = Number(this.route.snapshot.paramMap.get('id'));
  protected readonly todayValue = today();
  protected readonly tab = signal<Tab>('ledger');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  private readonly customerId = signal(0);

  protected readonly ledger = signal<LedgerView | null>(null);
  protected readonly statements = signal<StatementSummary[]>([]);
  protected readonly statement = signal<StatementDetail | null>(null);
  protected readonly balances = signal<BalanceRequestView[]>([]);
  protected readonly quotes = signal<SettlementQuoteView[]>([]);
  protected readonly quoteText = signal<string | null>(null);
  protected readonly disputes = signal<DisputeView[]>([]);
  protected readonly authorities = signal<AuthorisationView[]>([]);
  protected readonly changes = signal<ChangeView[]>([]);
  protected readonly versions = signal<TermVersionView[]>([]);
  protected readonly notices = signal<DefaultNoticeView[]>([]);
  protected readonly eligibility = signal<EligibilityView | null>(null);
  protected readonly history = signal<StateChangeView[]>([]);
  protected readonly prescription = signal<PrescriptionInfo | null>(null);

  protected tabs(): { key: Tab; label: string }[] {
    const all: { key: Tab; label: string }[] = [
      { key: 'ledger', label: 'Ledger' }, { key: 'statements', label: 'Statements' }, { key: 'settlement', label: 'Settlement' }, { key: 'disputes', label: 'Disputes' },
    ];
    return this.auth.isStaff()
      ? [...all, { key: 'debit', label: 'Debit orders' }, { key: 'changes', label: 'Changes' }, { key: 'collections', label: 'Collections' }]
      : all;
  }

  ngOnInit(): void {
    this.api.getJson<{ customerId: number }>(`loans/${this.id}`).subscribe({ next: (l) => this.customerId.set(l.customerId), error: (e) => this.error.set(apiError(e)) });
    this.reload();
  }

  protected select(tab: Tab): void {
    this.tab.set(tab);
    this.error.set(null);
    this.message.set(null);
    this.reload();
  }

  protected rand(cents: number): string {
    return (cents / 100).toFixed(2);
  }

  protected startOfMonth(): string {
    return today().slice(0, 8) + '01';
  }

  protected reload(): void {
    const id = this.id;
    const fail = (e: unknown) => this.error.set(apiError(e));
    switch (this.tab()) {
      case 'ledger': this.api.getJson<LedgerView>(`loans/${id}/ledger`).subscribe({ next: (v) => this.ledger.set(v), error: fail }); break;
      case 'statements':
        this.api.getJson<StatementSummary[]>(`loans/${id}/statements`).subscribe({ next: (v) => this.statements.set(v), error: fail });
        this.api.getJson<BalanceRequestView[]>(`loans/${id}/balance-requests`).subscribe({ next: (v) => this.balances.set(v), error: fail });
        break;
      case 'settlement': this.api.getJson<SettlementQuoteView[]>(`loans/${id}/settlement-quotes`).subscribe({ next: (v) => this.quotes.set(v), error: fail }); break;
      case 'disputes': this.api.getJson<DisputeView[]>(`loans/${id}/disputes`).subscribe({ next: (v) => this.disputes.set(v), error: fail }); break;
      case 'debit': this.api.getJson<AuthorisationView[]>(`loans/${id}/payment-authorisations`).subscribe({ next: (v) => this.authorities.set(v), error: fail }); break;
      case 'changes':
        this.api.getJson<ChangeView[]>(`loans/${id}/changes`).subscribe({ next: (v) => this.changes.set(v), error: fail });
        this.api.getJson<TermVersionView[]>(`loans/${id}/term-versions`).subscribe({ next: (v) => this.versions.set(v), error: fail });
        break;
      case 'collections':
        this.api.getJson<EligibilityView>(`loans/${id}/enforcement-eligibility`).subscribe({ next: (v) => this.eligibility.set(v), error: fail });
        this.api.getJson<DefaultNoticeView[]>(`loans/${id}/default-notices`).subscribe({ next: (v) => this.notices.set(v), error: fail });
        this.api.getJson<StateChangeView[]>(`loans/${id}/state-history`).subscribe({ next: (v) => this.history.set(v), error: fail });
        this.api.getJson<PrescriptionInfo>(`loans/${id}/prescription`).subscribe({ next: (v) => this.prescription.set(v), error: fail });
        break;
    }
  }

  private act<T>(call: Observable<T>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.message.set(ok); this.reload(); },
      error: (e) => { this.busy.set(false); this.error.set(apiError(e)); this.reload(); },
    });
  }

  protected readStatement(id: number): void {
    this.api.getJson<StatementDetail>(`statements/${id}`).subscribe({ next: (s) => this.statement.set(s), error: (e) => this.error.set(apiError(e)) });
  }

  protected makeStatement(from: string, to: string): void {
    this.act(this.api.postJson(`loans/${this.id}/statements`, { periodStart: from, periodEnd: to }), 'Statement issued and delivered.');
  }

  protected setInterval(months: string, agreedOn: string): void {
    this.act(this.api.putJson(`loans/${this.id}/statement-interval`, { months: Number(months), agreedOn }), 'Statement frequency saved.');
  }

  protected requestBalance(channel: string, note: string): void {
    const oral = channel === 'Phone';
    this.act(this.api.postJson(`loans/${this.id}/balance-requests`, { channel, oral, callNote: note || null, staffOverride: false }), 'Request recorded.');
  }

  protected deliverBalance(id: number): void {
    this.act(this.api.postJson(`balance-requests/${id}/deliver`), 'Balance statement delivered.');
  }

  protected quote(): void {
    this.act(this.api.postJson(`loans/${this.id}/settlement-quotes`), 'Settlement figure calculated.');
  }

  protected deliverQuote(id: number): void {
    this.act(this.api.postJson(`settlement-quotes/${id}/deliver`), 'Delivered. The figure is now locked.');
  }

  protected payQuote(id: number): void {
    this.act(this.api.postJson(`settlement-quotes/${id}/pay`), 'Payment recorded. The loan is settled.');
  }

  protected dispute(reasons: string, amount: string): void {
    this.act(this.api.postJson(`loans/${this.id}/disputes`, {
      channel: this.auth.isStaff() ? 'Email' : 'Website', reasons, disputedAmount: Number(amount || 0), entryIds: [],
    }), 'Dispute recorded.');
  }

  protected answer(id: number, text: string, wrong: boolean): void {
    this.act(this.api.postJson(`disputes/${id}/answer`, { entryWasWrong: wrong, response: text, outcome: null }), 'Answer recorded.');
  }

  protected closeDispute(id: number): void {
    this.act(this.api.postJson(`disputes/${id}/close`), 'Dispute closed.');
  }

  protected authorise(bank: string, holder: string, account: string, max: string, days: string, how: string): void {
    this.act(this.api.postJson(`loans/${this.id}/payment-authorisations`, {
      bankName: bank, accountHolder: holder, accountNumber: account, maxAmount: Number(max || 0), formulaIsAmountDue: true, permittedDays: days, consentEvidence: how,
    }), 'Authority saved. Send Form 27 and mark it in writing before the first debit.');
  }

  protected inWriting(id: number): void {
    this.act(this.api.postJson(`payment-authorisations/${id}/writing`, { on: today() }), 'Marked as in writing.');
  }

  protected form27(id: number): void {
    this.act(this.api.postJson(`payment-authorisations/${id}/form27`), 'Form 27 sent.');
  }

  protected cancelAuthority(id: number): void {
    this.act(this.api.postJson(`payment-authorisations/${id}/cancel`, { byConsumer: true, reason: 'Cancelled by the consumer' }), 'Authority cancelled.');
  }

  protected requestChange(subject: string, value: string, description: string, agreed: boolean, variable: boolean): void {
    this.act(this.api.postJson(`loans/${this.id}/changes`, {
      subject, description, oldValue: null, newValue: Number(value), agreedByConsumer: agreed, variableRate: variable,
    }), 'Change requested.');
  }

  protected changeStep(id: number, step: 'notice' | 'sign' | 'apply'): void {
    this.act(this.api.postJson(`changes/${id}/${step}`), 'Done.');
  }

  protected noticePreference(method: string, location: string): void {
    this.act(this.api.putJson(`customers/${this.customerId()}/section129-preference`, { method, location: location || null }), 'Choice recorded.');
  }

  protected createNotice(): void {
    this.act(this.api.postJson(`loans/${this.id}/default-notices`), 'Default notice created and a courtesy copy sent.');
  }

  protected proof(id: number, tracking: string, post: string, who: string, mark: string, on: string): void {
    this.act(this.api.postJson(`default-notices/${id}/delivery`, {
      tracking: tracking || null, postalConfirmation: post || null, recipient: who || null, mark: mark || null, deliveredOn: on,
    }), 'Proof of delivery recorded.');
  }

  protected enforce(): void {
    this.act(this.api.postJson(`loans/${this.id}/enforcement`, { kind: 'LegalHandover', notes: null }), 'Enforcement started.');
  }
}
