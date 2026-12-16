import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { today } from '../../core/format';
import {
  AdverseActionView, AgingRow, DebtReviewView, DisputeView, EpisodeView, LegalOrderView, StaffTaskView,
} from '../../core/models';
import { Badge } from '../../shared/badge';

type Tab = 'aging' | 'disputes' | 'approvals' | 'tasks' | 'orders' | 'reviews';

@Component({
  selector: 'app-work-queues',
  imports: [DatePipe, RouterLink, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Collections and legal work</h1>
        <span class="sub">Arrears, disputes, second-person approvals, court orders and debt reviews.</span>
      </div>
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      <div class="tabs">
        @for (t of tabs; track t.key) {
          <button type="button" class="btn sm" [class.primary]="tab() === t.key" (click)="select(t.key)">{{ t.label }}</button>
        }
      </div>

      @switch (tab()) {
        @case ('aging') {
          <div class="stats">
            @for (a of aging(); track a.bucket) {
              <div class="stat"><div class="label">{{ a.bucket }} days</div><div class="value">{{ a.count }}</div><div class="muted">R{{ a.arrears.toFixed(2) }}</div></div>
            }
          </div>
          @if (auth.hasRole('Administrator', 'CollectionsAgent')) {
            <button class="btn" type="button" [disabled]="busy()" (click)="runDaily()">Run the daily default check</button>
          }
          <div class="card table-wrap mt">
            @if (episodes().length === 0) { <div class="empty">No loans in default.</div> } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th>In default since</th><th class="num">Days</th><th class="num">Business days</th><th>Bucket</th><th class="num">Arrears</th><th></th></tr></thead>
                <tbody>
                  @for (e of episodes(); track e.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', e.loanId, 'servicing']">Loan {{ e.loanId }}</a></td><td>{{ e.startDate }}</td>
                      <td class="num">{{ e.calendarDaysInDefault }}</td><td class="num">{{ e.businessDaysInDefault }}</td>
                      <td>{{ e.bucket }} @if (e.underRearrangement) { <span class="badge neutral">Re-arranged</span> }</td>
                      <td class="num">R{{ e.arrearsAmount.toFixed(2) }}</td>
                      <td class="right"><a class="btn sm" [routerLink]="['/loans', e.loanId, 'servicing']">Open</a></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('disputes') {
          <div class="card table-wrap">
            @if (disputes().length === 0) { <div class="empty">No open disputes.</div> } @else {
              <table class="table">
                <thead><tr><th>Number</th><th>Loan</th><th>Received</th><th>Reasons</th><th>Answer due</th><th>Status</th></tr></thead>
                <tbody>
                  @for (d of disputes(); track d.id) {
                    <tr [class.overdue]="!d.answeredAt && d.responseDue < todayValue">
                      <td>{{ d.disputeNumber }}</td><td><a [routerLink]="['/loans', d.loanId, 'servicing']">Loan {{ d.loanId }}</a></td>
                      <td>{{ d.receivedOn }}</td><td>{{ d.reasons }}</td><td>{{ d.responseDue }}</td><td><app-badge [value]="d.status" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('approvals') {
          <div class="card table-wrap">
            <h2>Adverse actions waiting for a second person</h2>
            <p class="muted">The person who asked cannot decide. A reason is required.</p>
            @if (actions().length === 0) { <div class="empty">Nothing waiting.</div> } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th>Action</th><th>Why</th><th>Asked by</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (a of actions(); track a.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', a.loanId, 'servicing']">Loan {{ a.loanId }}</a></td><td>{{ a.action }}</td><td>{{ a.description }}</td>
                      <td>{{ a.requestedBy }}<div class="muted">{{ a.requestedAt | date: 'medium' }}</div></td>
                      <td><app-badge [value]="a.status" /> @if (a.independentReason) { <div class="muted">{{ a.decidedBy }}: {{ a.independentReason }}</div> }</td>
                      <td class="right nowrap">
                        @if (a.status === 'Pending' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <input #why placeholder="Your reason" />
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="decide(a.id, true, why.value)">Approve</button>
                          <button class="btn sm danger" type="button" [disabled]="busy()" (click)="decide(a.id, false, why.value)">Reject</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('tasks') {
          <div class="card table-wrap">
            @if (tasks().length === 0) { <div class="empty">No open tasks.</div> } @else {
              <table class="table">
                <thead><tr><th>Task</th><th>Due</th><th class="num">Amount</th><th></th></tr></thead>
                <tbody>
                  @for (t of tasks(); track t.id) {
                    <tr [class.overdue]="t.dueOn < todayValue">
                      <td>{{ t.title }}<div class="muted">{{ t.details }}</div></td><td>{{ t.dueOn }}</td><td class="num">{{ t.amount === null ? '' : 'R' + t.amount.toFixed(2) }}</td>
                      <td class="right">
                        @if (auth.hasRole('Administrator', 'CollectionsAgent', 'Finance')) {
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="done(t.id)">Mark done</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        }

        @case ('orders') {
          <div class="card table-wrap">
            <h2>Court and Tribunal orders</h2>
            <p class="muted">An order takes effect on the account only after a second person approves it.</p>
            @if (orders().length === 0) { <div class="empty">No orders.</div> } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th>Order</th><th>Dated</th><th>Effective</th><th>Copy</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (o of orders(); track o.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', o.loanId, 'servicing']">Loan {{ o.loanId }}</a></td><td>{{ o.type }}</td><td>{{ o.orderDate }}</td>
                      <td>{{ o.effectiveFrom }} @if (o.effectiveTo) { to {{ o.effectiveTo }} }</td><td>{{ o.copyReference }}</td>
                      <td><app-badge [value]="o.status" /> <div class="muted">{{ o.recordedBy }}</div></td>
                      <td class="right nowrap">
                        @if (o.status === 'PendingApproval' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="decideOrder(o.id, true)">Approve</button>
                          <button class="btn sm danger" type="button" [disabled]="busy()" (click)="decideOrder(o.id, false)">Reject</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
            <div class="card mt">
              <h2>Record an order</h2>
              <div class="row">
                <input #loan type="number" placeholder="Loan id" style="width: 100px" />
                <select #type>
                  <option value="SuspendedUntil">Suspended until</option><option value="Restructured">Restructured</option><option value="DeclaredUnlawfulVoid">Declared unlawful and void</option>
                  <option value="DeclaredRecklessSetAside">Declared reckless, set aside</option><option value="ProvisionSevered">Provision severed</option>
                </select>
                <input #from type="date" [value]="todayValue" /><input #to type="date" />
                <input #rate type="number" step="0.01" placeholder="New monthly rate % (restructure)" />
                <input #copy placeholder="Where the copy is kept" />
                <button class="btn primary" type="button" [disabled]="busy()" (click)="record(loan.value, type.value, from.value, to.value, rate.value, copy.value)">Record</button>
              </div>
            </div>
          }
        }

        @case ('reviews') {
          <div class="card table-wrap">
            <h2>Debt review</h2>
            <p class="muted">Collection stops while a review is open. A termination notice cannot be given before the decision date.</p>
            @if (reviews().length === 0) { <div class="empty">No debt reviews.</div> } @else {
              <table class="table">
                <thead><tr><th>Customer</th><th>Applied</th><th>Counsellor</th><th>Decision due</th><th>Status</th><th></th></tr></thead>
                <tbody>
                  @for (r of reviews(); track r.id) {
                    <tr>
                      <td><a [routerLink]="['/customers', r.customerId]">Customer {{ r.customerId }}</a></td><td>{{ r.applicationDate }}</td><td>{{ r.counsellorName }}</td>
                      <td [class.overdue]="r.status === 'Open' && r.terminationDecisionDue < todayValue">{{ r.terminationDecisionDue }}</td>
                      <td><app-badge [value]="r.status" /> <div class="muted">{{ r.outcome }}</div></td>
                      <td class="right nowrap">
                        @if (r.status === 'Open' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <button class="btn sm" type="button" [disabled]="busy() || r.terminationDecisionDue > todayValue" (click)="terminate(r.id)">Give termination notice</button>
                        }
                        @if (r.status !== 'Cleared' && auth.hasRole('Administrator', 'ComplianceOfficer')) {
                          <button class="btn sm good" type="button" [disabled]="busy()" (click)="outcome(r.id, 'VoluntaryPlan')">Plan agreed</button>
                          <button class="btn sm" type="button" [disabled]="busy()" (click)="outcome(r.id, 'Form17Point2Rejection')">Rejected</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
          @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
            <div class="card mt">
              <h2>Record a debt review notice</h2>
              <div class="row">
                <input #cust type="number" placeholder="Customer id" style="width: 120px" />
                <input #applied type="date" [value]="todayValue" />
                <input #counsellor placeholder="Debt counsellor" />
                <button class="btn primary" type="button" [disabled]="busy()" (click)="openReview(cust.value, applied.value, counsellor.value)">Record</button>
              </div>
            </div>
          }
        }
      }
    </div>
  `,
})
export class WorkQueues implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly todayValue = today();
  protected readonly tabs: { key: Tab; label: string }[] = [
    { key: 'aging', label: 'Arrears' }, { key: 'disputes', label: 'Disputes' }, { key: 'approvals', label: 'Approvals' },
    { key: 'tasks', label: 'Tasks' }, { key: 'orders', label: 'Court orders' }, { key: 'reviews', label: 'Debt review' },
  ];
  protected readonly tab = signal<Tab>('aging');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly aging = signal<AgingRow[]>([]);
  protected readonly episodes = signal<EpisodeView[]>([]);
  protected readonly disputes = signal<DisputeView[]>([]);
  protected readonly actions = signal<AdverseActionView[]>([]);
  protected readonly tasks = signal<StaffTaskView[]>([]);
  protected readonly orders = signal<LegalOrderView[]>([]);
  protected readonly reviews = signal<DebtReviewView[]>([]);

  ngOnInit(): void {
    this.reload();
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
      case 'aging':
        this.api.getJson<AgingRow[]>('default-episodes/aging').subscribe({ next: (v) => this.aging.set(v), error: fail });
        this.api.getJson<EpisodeView[]>('default-episodes').subscribe({ next: (v) => this.episodes.set(v), error: fail });
        break;
      case 'disputes': this.api.getJson<DisputeView[]>('disputes').subscribe({ next: (v) => this.disputes.set(v), error: fail }); break;
      case 'approvals': this.api.getJson<AdverseActionView[]>('adverse-actions').subscribe({ next: (v) => this.actions.set(v), error: fail }); break;
      case 'tasks': this.api.getJson<StaffTaskView[]>('staff-tasks').subscribe({ next: (v) => this.tasks.set(v), error: fail }); break;
      case 'orders': this.api.getJson<LegalOrderView[]>('legal-orders').subscribe({ next: (v) => this.orders.set(v), error: fail }); break;
      case 'reviews': this.api.getJson<DebtReviewView[]>('debt-reviews').subscribe({ next: (v) => this.reviews.set(v), error: fail }); break;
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

  protected runDaily(): void {
    this.act(this.api.postJson('collections/run-daily'), 'Daily default check finished.');
  }

  protected decide(id: number, approve: boolean, reason: string): void {
    this.act(this.api.postJson(`adverse-actions/${id}/decide`, { approve, reason }), approve ? 'Approved.' : 'Rejected.');
  }

  protected done(id: number): void {
    this.act(this.api.postJson(`staff-tasks/${id}/done`), 'Task done.');
  }

  protected decideOrder(id: number, approve: boolean): void {
    this.act(this.api.postJson(`legal-orders/${id}/decide`, { approve }), approve ? 'Order applied to the account.' : 'Order rejected.');
  }

  protected record(loan: string, type: string, from: string, to: string, rate: string, copy: string): void {
    this.act(this.api.postJson(`loans/${Number(loan)}/legal-orders`, {
      type, orderDate: from, effectiveFrom: from, effectiveTo: to || null, copyReference: copy, notes: null,
      restructureMonths: null, restructureRatePercent: rate ? Number(rate) : null, restructureServiceFee: null,
    }), 'Order recorded. A second person must approve it.');
  }

  protected terminate(id: number): void {
    this.act(this.api.postJson(`debt-reviews/${id}/termination-notice`, { on: today() }), 'Termination notice recorded.');
  }

  protected outcome(id: number, outcome: string): void {
    this.act(this.api.postJson(`debt-reviews/${id}/outcome`, { outcome, on: today(), notes: null }), 'Outcome recorded.');
  }

  protected openReview(customer: string, applied: string, counsellor: string): void {
    this.act(this.api.postJson(`customers/${Number(customer)}/debt-reviews`, {
      applicationDate: applied, counsellor, contact: null, loanIds: [],
    }), 'Debt review recorded. The consumer\'s open loans are on hold.');
  }
}
