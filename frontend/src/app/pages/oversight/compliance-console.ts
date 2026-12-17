import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import {
  BureauChallengeView, BureauEventView, CommunicationView, ComplaintView, ComplianceRunView, ComplianceTestView, DashboardView,
  DeletionView, ExceptionView, LegalHoldView, OptOutReportView,
} from '../../core/models';
import { Badge } from '../../shared/badge';
import { Inspection } from './inspection';

type Tab = 'dashboard' | 'exceptions' | 'complaints' | 'bureau' | 'marketing' | 'records' | 'inspection';

const SEVERITY_TONE: Record<string, string> = { Critical: 'bad', High: 'bad', Medium: 'warn', Low: 'neutral' };

@Component({
  selector: 'app-compliance-console',
  imports: [DatePipe, RouterLink, Badge, Inspection],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Compliance console</h1>
        <span class="sub">The daily tests, complaints, bureau queue, marketing, records, privacy and inspection extracts.</span>
      </div>
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      <div class="tabs">
        @for (t of tabs; track t.key) {
          <button type="button" class="btn sm" [class.primary]="tab() === t.key" (click)="select(t.key)">{{ t.label }}</button>
        }
      </div>

      @switch (tab()) {
        @case ('dashboard') {
          @if (dashboard(); as d) {
            <div class="stats">
              @for (m of d.metrics; track m.key) {
                <div class="stat" [title]="m.definition" [class.bad]="m.key === 'exceptions.critical' && m.value > 0">
                  <div class="label">{{ m.label }}</div><div class="value">{{ m.value }}</div>
                </div>
              }
            </div>
            <p class="muted">Point at a figure to see how it is worked out.</p>
            <div class="card table-wrap">
              <h2>Metrics dictionary</h2>
              <table class="table">
                <thead><tr><th>Metric</th><th class="num">Value</th><th>Definition</th></tr></thead>
                <tbody>
                  @for (m of d.metrics; track m.key) { <tr><td>{{ m.label }}</td><td class="num">{{ m.value }}</td><td class="muted">{{ m.definition }}</td></tr> }
                </tbody>
              </table>
            </div>
          }
        }

        @case ('exceptions') {
          <div class="row">
            @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
              <button class="btn primary" type="button" [disabled]="busy()" (click)="runTests()">Run the tests now</button>
            }
            <span class="muted">{{ tests().length }} tests run each day.</span>
          </div>
          @if (runs()[0]; as r) {
            <p class="muted">Last run {{ r.runAt | date: 'medium' }} by {{ r.runBy }}: {{ r.findings }} finding(s), {{ r.openExceptions }} open.</p>
          }
          <div class="card table-wrap mt">
            @if (exceptions().length === 0) { <div class="empty">No open exceptions.</div> } @else {
              <table class="table">
                <thead><tr><th>Severity</th><th>Test</th><th>Finding</th><th>Owner</th><th>Due</th><th></th></tr></thead>
                <tbody>
                  @for (e of exceptions(); track e.id) {
                    <tr [class.overdue]="e.escalated">
                      <td><span [class]="'badge ' + tone(e.severity)">{{ e.severity }}</span></td>
                      <td>{{ e.testId }}<div class="muted">{{ e.ncaSection }}</div></td>
                      <td>{{ e.description }}<div class="muted">{{ e.recommendedAction }}</div></td>
                      <td>{{ e.owner }}</td>
                      <td>{{ e.dueOn }} @if (e.escalated) { <span class="badge bad">Escalated</span> }</td>
                      <td class="right nowrap">
                        @if (e.loanId) { <a class="btn sm" [routerLink]="['/loans', e.loanId, 'servicing']">Loan</a> }
                        @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <input #notes placeholder="What was done" />
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="resolve(e.id, notes.value)">Resolve</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          <div class="card mt table-wrap">
            <h2>The tests</h2>
            <table class="table">
              <thead><tr><th>Test</th><th>Checks</th><th>Section</th></tr></thead>
              <tbody>@for (t of tests(); track t.id) { <tr><td>{{ t.id }}</td><td>{{ t.name }}</td><td class="muted">{{ t.section }}</td></tr> }</tbody>
            </table>
          </div>
        }

        @case ('complaints') {
          <div class="card table-wrap">
            @if (complaints().length === 0) { <div class="empty">No open complaints.</div> } @else {
              <table class="table">
                <thead><tr><th>Reference</th><th>Complaint</th><th>Answer due</th><th>Route</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (c of complaints(); track c.id) {
                    <tr [class.overdue]="c.status === 'Open' && c.responseDue < todayValue">
                      <td>{{ c.reference }}<div class="muted">{{ c.receivedOn }}</div></td>
                      <td>{{ c.category }}<div class="muted">{{ c.description }}</div></td>
                      <td>{{ c.responseDue }}</td>
                      <td>{{ c.route }} <span class="muted">{{ c.routeReference }}</span></td>
                      <td><app-badge [value]="c.status" /> @if (c.outcome) { <div class="muted">{{ c.outcome }}</div> }</td>
                      <td class="right nowrap">
                        @if (auth.hasRole('Administrator', 'ComplianceOfficer') && c.status !== 'Closed') {
                          <input #text placeholder="Outcome or root cause" />
                          <button class="btn sm" type="button" [disabled]="busy()" (click)="route(c.id, 'Ombud', text.value)">Send to ombud</button>
                          <button class="btn sm" type="button" [disabled]="busy()" (click)="resolveComplaint(c.id, text.value)">Resolve</button>
                          @if (c.status === 'Resolved') { <button class="btn sm good" type="button" [disabled]="busy()" (click)="closeComplaint(c.id)">Close</button> }
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          <div class="card mt">
            <h2>Log a complaint</h2>
            <div class="row">
              <input #cust type="number" placeholder="Customer id" style="width: 120px" />
              <input #cat placeholder="Category" />
              <input #desc placeholder="What happened" style="min-width: 280px" />
              <button class="btn primary" type="button" [disabled]="busy()" (click)="openComplaint(cust.value, cat.value, desc.value)">Log</button>
            </div>
          </div>
        }

        @case ('bureau') {
          <div class="row">
            @if (auth.hasRole('Administrator', 'Finance')) {
              <button class="btn primary" type="button" [disabled]="busy()" (click)="submitBureau()">Send what is ready</button>
            }
            <span class="muted">The bureau connection is a mock until a live one is set up. Nothing leaves the system.</span>
          </div>
          <div class="card table-wrap mt">
            <h2>Queue</h2>
            @if (events().length === 0) { <div class="empty">Nothing queued.</div> } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th>Event</th><th>On</th><th>Send by</th><th>Status</th></tr></thead>
                <tbody>
                  @for (e of events(); track e.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', e.loanId, 'servicing']">Loan {{ e.loanId }}</a></td><td>{{ e.type }}</td><td>{{ e.occurredOn }}</td><td>{{ e.mustBeSentBy }}</td>
                      <td><app-badge [value]="e.status" /> @if (e.heldReason) { <div class="muted">{{ e.heldReason }} {{ e.heldUntil }}</div> } @if (e.reference) { <div class="muted">{{ e.reference }}</div> }</td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          <div class="card table-wrap mt">
            <h2>Challenges by consumers</h2>
            @if (challenges().length === 0) { <div class="empty">No challenges.</div> } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th>Raised</th><th>What</th><th>Outcome</th><th></th></tr></thead>
                <tbody>
                  @for (c of challenges(); track c.id) {
                    <tr>
                      <td>Loan {{ c.loanId }}</td><td>{{ c.raisedOn }}</td><td>{{ c.description }}</td><td><app-badge [value]="c.outcome" /></td>
                      <td class="right nowrap">
                        @if (c.outcome === 'Pending' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <input #ev placeholder="Evidence searched" />
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="challenge(c.id, true, ev.value)">Upheld</button>
                          <button class="btn sm" type="button" [disabled]="busy()" (click)="challenge(c.id, false, ev.value)">Rejected</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('marketing') {
          <div class="card table-wrap">
            <h2>Advertisements and solicitations</h2>
            <p class="muted">Rates and amounts come from the live product through merge fields. A second person approves, and a price change sends the item back for approval.</p>
            @if (items().length === 0) { <div class="empty">None yet.</div> } @else {
              <table class="table">
                <thead><tr><th>Title</th><th>Kind</th><th>Channel</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (i of items(); track i.id) {
                    <tr>
                      <td>{{ i.title }}<div class="muted">{{ i.body }}</div></td><td>{{ i.kind }}</td><td>{{ i.channel }}</td>
                      <td><app-badge [value]="i.status" /> @if (i.approvedBy) { <div class="muted">by {{ i.approvedBy }}</div> }</td>
                      <td class="right nowrap">
                        @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          @if (i.status === 'Draft') { <button class="btn sm good" type="button" [disabled]="busy()" (click)="approveItem(i.id)">Approve</button> }
                          @if (i.status === 'Approved') {
                            <input #ids placeholder="Customer ids, e.g. 1,2" />
                            <button class="btn sm" type="button" [disabled]="busy()" (click)="sendItem(i.id, ids.value)">Send</button>
                          }
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          <div class="card mt">
            <h2>New item</h2>
            <p class="muted" ngNonBindable>Merge fields: {{FirstLoanRate}}, {{SubsequentLoanRate}}, {{ServiceFee}}, {{MinAmount}}, {{MaxAmount}}, {{MaxTerm}}. Typed figures are refused.</p>
            <div class="row">
              <input #title placeholder="Title" />
              <input #body placeholder="Text, using merge fields for every figure" style="min-width: 340px" />
              <input #product type="number" placeholder="Product id" style="width: 110px" />
              <select #channel><option>Email</option><option>Sms</option></select>
              <button class="btn primary" type="button" [disabled]="busy()" (click)="createItem(title.value, body.value, product.value, channel.value)">Save draft</button>
            </div>
          </div>
          <div class="card mt">
            <h2>Marketing choices and breaches</h2>
            <p class="muted">What consumers chose (telemarketing, list sharing, mass messages, limit increases) and any marketing sent against a choice. A purpose is recorded with the report.</p>
            <div class="row">
              <select #op aria-label="Purpose of the report">
                <option value="">Choose a purpose…</option>
                @for (p of purposes(); track p) { <option [value]="p">{{ p }}</option> }
              </select>
              <button class="btn" type="button" [disabled]="busy() || !op.value" (click)="loadOptOut(op.value)">Show the report</button>
            </div>
            @if (optOut(); as r) {
              <div class="stats mt">
                <div class="stat"><div class="label">Customers with a choice</div><div class="value">{{ r.customersWithChoices }}</div></div>
                <div class="stat"><div class="label">Opted out of telemarketing</div><div class="value">{{ r.telemarketing }}</div></div>
                <div class="stat"><div class="label">Opted out of list sharing</div><div class="value">{{ r.listSharing }}</div></div>
                <div class="stat"><div class="label">Opted out of mass messages</div><div class="value">{{ r.massMessages }}</div></div>
                <div class="stat"><div class="label">Declined limit increases</div><div class="value">{{ r.limitIncreases }}</div></div>
                <div class="stat"><div class="label">Messages blocked by a choice</div><div class="value">{{ r.blockedSends }}</div></div>
                <div class="stat" [class.bad]="r.breaches.length > 0"><div class="label">Sent in breach</div><div class="value">{{ r.breaches.length }}</div></div>
              </div>
              @if (r.breaches.length > 0) {
                <div class="table-wrap mt">
                  <h3>Marketing sent in breach of a choice</h3>
                  <table class="table">
                    <thead><tr><th>When</th><th>Customer</th><th>What happened</th></tr></thead>
                    <tbody>@for (b of r.breaches; track b.kind + b.recordId) { <tr class="overdue"><td class="nowrap">{{ b.at | date: 'medium' }}</td><td>{{ b.customerId }}</td><td>{{ b.detail }}</td></tr> }</tbody>
                  </table>
                </div>
              }
              <div class="table-wrap mt">
                <h3>Customers who opted out</h3>
                @if (r.optOuts.length === 0) { <div class="empty">No opt-outs recorded.</div> } @else {
                  <table class="table">
                    <thead><tr><th>Customer</th><th>Telemarketing</th><th>List sharing</th><th>Mass messages</th><th>Limit increases</th><th>Chosen</th></tr></thead>
                    <tbody>
                      @for (o of r.optOuts; track o.customerId) {
                        <tr>
                          <td>{{ o.customer }}<div class="muted">#{{ o.customerId }}</div></td>
                          <td>{{ o.telemarketing ? 'Opted out' : '' }}</td><td>{{ o.listSharing ? 'Opted out' : '' }}</td>
                          <td>{{ o.massMessages ? 'Opted out' : '' }}</td><td>{{ o.limitIncreases ? 'Declined' : '' }}</td>
                          <td class="nowrap">{{ o.chosenAt | date: 'medium' }}<div class="muted">{{ o.channel }}, text {{ o.textVersion }}</div></td>
                        </tr>
                      }
                    </tbody>
                  </table>
                }
              </div>
            }
          </div>
        }

        @case ('inspection') { <app-inspection /> }

        @case ('records') {
          <div class="grid two">
            <div class="card table-wrap">
              <h2>Legal holds</h2>
              <p class="muted">Records under a hold cannot be deleted.</p>
              <table class="table">
                <thead><tr><th>Who</th><th>Reason</th><th>Placed</th><th></th></tr></thead>
                <tbody>
                  @for (h of holds(); track h.id) {
                    <tr>
                      <td>{{ h.customerId ? 'Customer ' + h.customerId : 'Loan ' + h.loanId }}</td><td>{{ h.reason }}</td>
                      <td>{{ h.placedAt | date: 'mediumDate' }}@if (h.releasedAt) { <div class="muted">Released</div> }</td>
                      <td class="right">@if (!h.releasedAt && auth.hasRole('Administrator', 'ComplianceOfficer')) { <button class="btn sm" type="button" [disabled]="busy()" (click)="release(h.id)">Release</button> }</td>
                    </tr>
                  }
                </tbody>
              </table>
              @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
                <div class="row mt">
                  <input #hc type="number" placeholder="Customer id" style="width: 120px" /><input #hr placeholder="Reason" />
                  <button class="btn" type="button" [disabled]="busy()" (click)="hold(hc.value, hr.value)">Place hold</button>
                </div>
              }
            </div>
            <div class="card table-wrap">
              <h2>Deletion requests</h2>
              <p class="muted">Only after the retention period, with no open loan or hold, and a second person's approval.</p>
              <table class="table">
                <thead><tr><th>Customer</th><th>Keep until</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (d of deletions(); track d.id) {
                    <tr>
                      <td>{{ d.customerId }}<div class="muted">{{ d.reason }}</div></td><td>{{ d.retentionEndsOn }}</td>
                      <td><app-badge [value]="d.status" /> @if (d.certificateHash) { <div class="muted">Certificate {{ d.certificateHash.slice(0, 12) }}</div> }</td>
                      <td class="right nowrap">
                        @if (d.status === 'Pending' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <button class="btn sm danger" type="button" [disabled]="busy()" (click)="decideDeletion(d.id, true)">Approve and erase</button>
                          <button class="btn sm" type="button" [disabled]="busy()" (click)="decideDeletion(d.id, false)">Reject</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
              @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
                <div class="row mt">
                  <input #dc type="number" placeholder="Customer id" style="width: 120px" /><input #dr placeholder="Reason" />
                  <button class="btn" type="button" [disabled]="busy()" (click)="requestDeletion(dc.value, dr.value)">Request deletion</button>
                </div>
              }
            </div>
          </div>
        }
      }
    </div>
  `,
})
export class ComplianceConsole implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly todayValue = new Date().toISOString().slice(0, 10);
  protected readonly tabs: { key: Tab; label: string }[] = [
    { key: 'dashboard', label: 'Dashboard' }, { key: 'exceptions', label: 'Exceptions' }, { key: 'complaints', label: 'Complaints' },
    { key: 'bureau', label: 'Credit bureau' }, { key: 'marketing', label: 'Marketing' }, { key: 'records', label: 'Records and privacy' },
    { key: 'inspection', label: 'Inspection and exports' },
  ];
  protected readonly tab = signal<Tab>('dashboard');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly dashboard = signal<DashboardView | null>(null);
  protected readonly exceptions = signal<ExceptionView[]>([]);
  protected readonly runs = signal<ComplianceRunView[]>([]);
  protected readonly tests = signal<ComplianceTestView[]>([]);
  protected readonly complaints = signal<ComplaintView[]>([]);
  protected readonly events = signal<BureauEventView[]>([]);
  protected readonly challenges = signal<BureauChallengeView[]>([]);
  protected readonly items = signal<CommunicationView[]>([]);
  protected readonly holds = signal<LegalHoldView[]>([]);
  protected readonly deletions = signal<DeletionView[]>([]);
  protected readonly purposes = signal<string[]>([]);
  protected readonly optOut = signal<OptOutReportView | null>(null);

  ngOnInit(): void {
    this.reload();
  }

  protected tone(severity: string): string {
    return SEVERITY_TONE[severity] ?? 'neutral';
  }

  protected select(tab: Tab): void {
    this.tab.set(tab);
    this.error.set(null);
    this.message.set(null);
    this.reload();
  }

  protected reload(): void {
    const fail = (e: unknown) => this.error.set(apiError(e));
    switch (this.tab()) {
      case 'dashboard': this.api.getJson<DashboardView>('dashboard').subscribe({ next: (v) => this.dashboard.set(v), error: fail }); break;
      case 'exceptions':
        this.api.getJson<ExceptionView[]>('compliance/exceptions').subscribe({ next: (v) => this.exceptions.set(v), error: fail });
        this.api.getJson<ComplianceRunView[]>('compliance/runs').subscribe({ next: (v) => this.runs.set(v), error: fail });
        this.api.getJson<ComplianceTestView[]>('compliance/tests').subscribe({ next: (v) => this.tests.set(v), error: fail });
        break;
      case 'complaints': this.api.getJson<ComplaintView[]>('complaints').subscribe({ next: (v) => this.complaints.set(v), error: fail }); break;
      case 'bureau':
        this.api.getJson<BureauEventView[]>('bureau/events').subscribe({ next: (v) => this.events.set(v), error: fail });
        this.api.getJson<BureauChallengeView[]>('bureau/challenges').subscribe({ next: (v) => this.challenges.set(v), error: fail });
        break;
      case 'marketing':
        this.api.getJson<CommunicationView[]>('communications').subscribe({ next: (v) => this.items.set(v), error: fail });
        this.api.getJson<string[]>('export-purposes').subscribe({ next: (v) => this.purposes.set(v), error: fail });
        break;
      case 'records':
        this.api.getJson<LegalHoldView[]>('legal-holds').subscribe({ next: (v) => this.holds.set(v), error: fail });
        this.api.getJson<DeletionView[]>('deletion-requests').subscribe({ next: (v) => this.deletions.set(v), error: fail });
        break;
    }
  }

  private act<T>(call: Observable<T>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.message.set(ok); this.reload(); },
      error: (e) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected runTests(): void { this.act(this.api.postJson('compliance/run'), 'Tests finished.'); }
  protected resolve(id: number, notes: string): void { this.act(this.api.postJson(`compliance/exceptions/${id}/resolve`, { notes }), 'Resolved.'); }
  protected submitBureau(): void { this.act(this.api.postJson('bureau/submit'), 'Ready items were sent.'); }
  protected challenge(id: number, upheld: boolean, evidence: string): void {
    this.act(this.api.postJson(`bureau/challenges/${id}/resolve`, { upheld, evidence }), 'Challenge resolved.');
  }
  protected openComplaint(customer: string, category: string, description: string): void {
    this.act(this.api.postJson('complaints', { customerId: Number(customer), loanIds: [], category, description, channel: 'Staff', disputeId: null }), 'Complaint logged.');
  }
  protected route(id: number, route: string, reference: string): void {
    this.act(this.api.postJson(`complaints/${id}/route`, { route, reference, on: null }), 'Routed. Put the ombud reference in the box.');
  }
  protected resolveComplaint(id: number, text: string): void {
    this.act(this.api.postJson(`complaints/${id}/resolve`, { outcome: text, compensation: null, rootCause: text }), 'Resolved.');
  }
  protected closeComplaint(id: number): void { this.act(this.api.postJson(`complaints/${id}/close`), 'Closed.'); }
  protected createItem(title: string, body: string, product: string, channel: string): void {
    this.act(this.api.postJson('communications', { kind: 'Advertisement', title, body, loanProductId: Number(product), channel }), 'Draft saved.');
  }
  protected approveItem(id: number): void { this.act(this.api.postJson(`communications/${id}/approve`), 'Approved.'); }
  protected loadOptOut(purpose: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.getJson<OptOutReportView>('marketing/opt-out-report', { purpose }).subscribe({
      next: (v) => { this.busy.set(false); this.optOut.set(v); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
  protected sendItem(id: number, ids: string): void {
    const customerIds = ids.split(',').map((x) => Number(x.trim())).filter((x) => x > 0);
    this.act(this.api.postJson(`communications/${id}/send`, { customerIds }), 'Sent. Customers who opted out were skipped and recorded.');
  }
  protected hold(customer: string, reason: string): void { this.act(this.api.postJson('legal-holds', { customerId: Number(customer), loanId: null, reason }), 'Hold placed.'); }
  protected release(id: number): void { this.act(this.api.postJson(`legal-holds/${id}/release`), 'Released.'); }
  protected requestDeletion(customer: string, reason: string): void {
    this.act(this.api.postJson('deletion-requests', { customerId: Number(customer), reason }), 'Requested. A second person must approve.');
  }
  protected decideDeletion(id: number, approve: boolean): void {
    this.act(this.api.postJson(`deletion-requests/${id}/decide`, { approve }), approve ? 'Personal details erased and a certificate recorded.' : 'Rejected.');
  }
}
