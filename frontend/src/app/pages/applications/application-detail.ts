import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, catchError, forkJoin, of, switchMap } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { blankToNull, today } from '../../core/format';
import {
  Agreement, Assessment, CustomerDocument, Decision, InsuranceCover, LoanApplication, LoanProduct, Quotation, ReasonRequest,
  REQUIRED_DOCUMENT_TYPES, Understanding,
} from '../../core/models';
import { Badge } from '../../shared/badge';
import { HumanizePipe } from '../../shared/humanize.pipe';

@Component({
  selector: 'app-application-detail',
  imports: [RouterLink, ReactiveFormsModule, DatePipe, DecimalPipe, Badge, HumanizePipe],
  template: `
    <div class="page">
      @if (application(); as a) {
        <div class="page-header">
          <h1>{{ a.applicationNumber }}</h1>
          <app-badge [value]="a.status" />
          <span class="spacer"></span>
          @if (a.status === 'Draft') {
            <a class="btn" [routerLink]="['/applications', a.id, 'edit']">Edit</a>
            <button class="btn primary" type="button" [disabled]="busy()" (click)="submit()">Submit</button>
          }
          @if (canWithdraw(a)) {
            <button class="btn danger" type="button" [disabled]="busy()" (click)="withdraw()">Withdraw</button>
          }
          @if (a.loanId) { <a class="btn good" [routerLink]="['/loans', a.loanId]">View loan</a> }
        </div>

        @if (error()) { <div class="alert error">{{ error() }}</div> }
        @if (message()) { <div class="alert success">{{ message() }}</div> }

        @if (a.status === 'UnderReview') {
          <div class="alert info">
            @if (auth.isAdmin()) { This application was referred to a credit officer: {{ a.decisionReason }} }
            @else { A staff member is reviewing your application. We will get back to you. }
          </div>
        }
        @if (a.status === 'Declined') {
          <div class="alert error">
            We are unable to offer you this loan. {{ a.decisionReason }}
          </div>
          <div class="card">
            <h2>Why was it declined?</h2>
            @if (reasons().length === 0) {
              <p class="muted">You may ask us for the main reason in writing.</p>
              <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="askReasons(a.id)">Ask for the reason in writing</button></div>
            } @else {
              @for (r of reasons(); track r.id) {
                <p>
                  Requested {{ r.requestedAt | date: 'mediumDate' }}; we will answer by {{ r.dueOn }}.
                  <app-badge [value]="r.status" />
                </p>
                @if (r.letterText) { <pre class="document">{{ r.letterText }}</pre> }
                @else if (auth.isAdmin()) { <p class="muted">Make and send the letter from <a routerLink="/reasons">Requests for reasons</a>.</p> }
              }
            }
          </div>
        }
        @if (a.incomeInconsistent && auth.isAdmin()) {
          <div class="alert info">The income declared differs from the income shown on the documents by more than the tolerance.</div>
        }

        <div class="grid two">
          <div class="card">
            <h2>Application</h2>
            <dl class="details">
              <dt>Customer</dt><dd><a [routerLink]="['/customers', a.customerId]">{{ a.customerName }}</a></dd>
              <dt>Product</dt><dd>{{ a.productName }}</dd>
              <dt>Requested</dt><dd>R{{ a.requestedAmount | number: '1.2-2' }} over {{ a.termMonths }} months</dd>
              <dt>Purpose</dt><dd>{{ a.purpose || '-' }}</dd>
              <dt>Channel</dt><dd>{{ a.channel | humanize }}</dd>
              <dt>Income</dt><dd>R{{ a.grossMonthlyIncome | number: '1.2-2' }} a month ({{ a.incomeType | humanize }})</dd>
              <dt>Declarations</dt>
              <dd>
                Court order: {{ a.declaredCourtOrder === null ? 'not answered' : a.declaredCourtOrder ? 'yes' : 'no' }};
                debt review: {{ a.declaredDebtReview === null ? 'not answered' : a.declaredDebtReview ? 'yes' : 'no' }};
                truth confirmed: {{ a.truthConfirmed ? 'yes' : 'no' }}
              </dd>
              <dt>Created</dt><dd>{{ a.createdAt | date: 'medium' }}</dd>
              @if (a.submittedAt) { <dt>Submitted</dt><dd>{{ a.submittedAt | date: 'medium' }}</dd> }
              @if (a.decidedAt) {
                <dt>Decided</dt><dd>{{ a.decidedAt | date: 'medium' }}{{ a.decidedBy ? ' by ' + a.decidedBy : '' }}</dd>
                <dt>Reason</dt><dd>{{ a.decisionReason || '-' }}</dd>
              }
            </dl>
          </div>

          <div class="card">
            <h2>Documents</h2>
            <ul class="checklist">
              @for (d of checklist(); track d.label) {
                <li [class]="d.ok ? 'ok' : 'missing'">{{ d.label }}</li>
              }
            </ul>
            <p class="muted">Documents are checked by a credit officer. <a [routerLink]="['/customers', a.customerId]">Manage documents</a></p>
          </div>
        </div>

        @if (auth.isAdmin()) {
          <div class="card">
            <h2>Affordability assessment (Regulation 23A)</h2>
            @if (latest(); as s) {
              <p>
                Result <app-badge [value]="s.result" />, over-indebtedness test <app-badge [value]="s.overIndebtedness" />
                <span class="muted">({{ s.assessedAt | date: 'short' }} by {{ s.assessedBy }}, rules {{ s.ruleVersion }})</span>
              </p>
              @if (s.messages) { <div class="alert info">{{ s.messages }}</div> }
              <div class="table-wrap">
                <table class="table">
                  <thead><tr><th>Step</th><th class="num">Amount</th><th>Note</th></tr></thead>
                  <tbody>
                    @for (step of s.steps; track step.name) {
                      <tr><td>{{ step.name }}</td><td class="num">{{ step.value | number: '1.2-2' }}</td><td class="muted">{{ step.note }}</td></tr>
                    }
                  </tbody>
                </table>
              </div>
              <p class="muted">
                Existing obligations from: {{ s.obligationsSource }}. Repayment history with us: {{ s.latePayments }} late payments, up to
                {{ s.maxDaysInArrears }} days in arrears{{ s.priorDefaultOrEnforcement ? ', a previous default' : '' }}.
                @if (s.bureauScore !== null) {
                  Bureau score {{ s.bureauScore }}, {{ s.bureauAdverseListing ? 'adverse listing' : 'no adverse listing' }}
                  ({{ s.bureauReference }}{{ s.bureauIsSimulated ? ', simulated' : '' }}).
                }
              </p>
            } @else {
              <div class="empty">No assessment yet. It is run when the application is submitted.</div>
            }

            @if (canReassess(a)) {
              <h3>Reassess</h3>
              <p class="muted">Lower declared expenses can only be accepted on an exceptional basis, with the Annexure A questionnaire and a reason.</p>
              <form [formGroup]="reassessForm" (ngSubmit)="reassess(a.id)">
                <div class="form-grid">
                  <div class="field check"><input id="lower" type="checkbox" formControlName="acceptLowerExpenses" /><label for="lower">Accept the lower declared expenses</label></div>
                  <div class="field check"><input id="annex" type="checkbox" formControlName="annexureACompleted" /><label for="annex">Annexure A questionnaire completed</label></div>
                  <div class="field wide"><label for="lreason">Reason</label><input id="lreason" formControlName="lowerExpensesReason" /></div>
                </div>
                <div class="actions"><button class="btn" type="submit" [disabled]="busy()">Run the assessment again</button></div>
              </form>
            }
          </div>

          <div class="card">
            <h2>Decision explained</h2>
            @if (decisions().length === 0) {
              <div class="empty">No decision yet.</div>
            } @else {
              <p>
                <app-badge [value]="decisions()[0].outcome" />
                {{ decisions()[0].dominantReason }}
                <span class="muted">(rules {{ decisions()[0].ruleVersion }}; {{ decisions()[0].isManual ? 'manual, ' + decisions()[0].decidedBy : 'automatic' }})</span>
              </p>
              <div class="table-wrap">
                <table class="table">
                  <thead><tr><th>Stage</th><th>Rule</th><th>Result</th><th>Detail</th></tr></thead>
                  <tbody>
                    @for (r of decisions()[0].rules; track r.rule) {
                      <tr>
                        <td>{{ r.stage }}</td>
                        <td>{{ r.rule }} @if (r.hardStop && r.result !== 'Pass') { <span class="badge bad">Legal hard stop</span> }</td>
                        <td><app-badge [value]="r.result === 'Decline' ? 'Declined' : r.result === 'Refer' ? 'Refer' : 'Pass'" /></td>
                        <td class="muted">{{ r.result === 'Pass' ? '' : r.message }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <p class="muted">All decisions: {{ decisions().length }}. Every one is kept with its inputs and the rule version used.</p>
            }

            @if (auth.hasRole('Administrator', 'CreditOfficer') && a.status === 'UnderReview') {
              <h3>Decide this referral</h3>
              @if (decisions()[0] && !decisions()[0].canOfficerOverride) {
                <div class="alert info">This referral is a legal hard stop. You can decline it but you cannot approve it.</div>
              }
              <form [formGroup]="decisionForm">
                <div class="field wide"><label for="reason">Reason (required)</label><input id="reason" formControlName="reason" /></div>
                <div class="actions">
                  <button class="btn good" type="button" [disabled]="busy() || (decisions()[0] && !decisions()[0].canOfficerOverride)" (click)="decide(a.id, true)">Approve</button>
                  <button class="btn danger" type="button" [disabled]="busy()" (click)="decide(a.id, false)">Decline</button>
                </div>
              </form>

              @if (understanding()?.passed === false && understanding()?.staffCleared === null) {
                <h3>The applicant did not pass the understanding check</h3>
                <p class="muted">
                  Script: explain the monthly payment, the total repayable, the number of payments and what happens when a payment is missed.
                  Ask whether they are happy to go ahead, then record the outcome.
                </p>
                <form [formGroup]="understandingForm">
                  <div class="field wide"><label for="unote">Outcome of the conversation</label><input id="unote" formControlName="note" /></div>
                  <div class="actions">
                    <button class="btn good" type="button" [disabled]="busy()" (click)="reviewUnderstanding(a.id, true)">They understand: proceed</button>
                    <button class="btn danger" type="button" [disabled]="busy()" (click)="reviewUnderstanding(a.id, false)">Do not proceed</button>
                  </div>
                </form>
              }
            }
          </div>
        }

        @if (a.status === 'Approved' && !a.loanId) {
          <div class="card">
            <h2>1. Your quotation</h2>
            @if (openQuote(); as q) {
              <div class="alert info">
                Quotation {{ q.quotationNumber }} is valid until <strong>{{ q.expiresOn }}</strong> (five business days). The interest rate and costs will not go up
                during this time.
              </div>
              <dl class="details">
                <dt>Amount of the new loan</dt><dd>R{{ q.principal | number: '1.2-2' }}</dd>
                @if (q.replacedLoanId) {
                  <dt>Pays off your earlier loan</dt><dd>R{{ q.settlementValue | number: '1.2-2' }}</dd>
                  <dt>Money you receive</dt><dd><strong>R{{ q.netProceeds | number: '1.2-2' }}</strong></dd>
                }
                <dt>Monthly payments</dt><dd>{{ q.termMonths }}</dd>
                <dt>Interest rate</dt><dd>{{ q.monthlyRatePercent | number: '1.0-2' }}% a month</dd>
                <dt>Interest</dt><dd>R{{ q.totalInterest | number: '1.2-2' }}</dd>
                <dt>Initiation fee</dt><dd>R{{ q.initiationFee | number: '1.2-2' }}{{ q.replacedLoanId ? ' (none on a replacement loan)' : '' }}</dd>
                <dt>Service fee</dt><dd>R{{ q.serviceFeePerMonth | number: '1.2-2' }} a month</dd>
                @if (q.insurance !== 'None') { <dt>Credit life insurance</dt><dd>R{{ q.insurancePremiumPerMonth | number: '1.2-2' }} a month</dd> }
                @if (q.vatOnFees > 0) { <dt>VAT on fees</dt><dd>R{{ q.vatOnFees | number: '1.2-2' }}</dd> }
                <dt>Total cost of credit</dt><dd><strong>R{{ q.totalCostOfCredit | number: '1.2-2' }}</strong></dd>
                <dt>Total you repay</dt><dd><strong>R{{ q.totalRepayable | number: '1.2-2' }}</strong></dd>
              </dl>
              <div class="table-wrap">
                <table class="table">
                  <thead><tr><th>#</th><th>Due</th><th class="num">Loan</th><th class="num">Interest</th><th class="num">Fees</th><th class="num">Payment</th></tr></thead>
                  <tbody>
                    @for (l of q.schedule; track l.number) {
                      <tr>
                        <td>{{ l.number }}</td><td class="nowrap">{{ l.dueDate }}</td>
                        <td class="num">{{ l.principal | number: '1.2-2' }}</td><td class="num">{{ l.interest | number: '1.2-2' }}</td>
                        <td class="num">{{ l.fees | number: '1.2-2' }}</td><td class="num">{{ l.total | number: '1.2-2' }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <details class="mt"><summary>Read the full quotation</summary><pre class="document">{{ q.documentText }}</pre></details>
              <p class="muted">Sent to you: {{ q.deliveryProof }}</p>
            } @else {
              @if (insuranceOffered()) {
                <div class="field">
                  <label for="insurance">Credit life insurance (optional)</label>
                  <select id="insurance" [value]="insurance()" (change)="insurance.set($any($event.target).value)">
                    <option value="None">No, I do not want insurance</option>
                    <option value="Life">Life cover</option>
                    <option value="LifeAndDisability">Life cover with temporary disability cover</option>
                  </select>
                  <span class="hint">You may refuse this cover, or use your own policy instead.</span>
                </div>
              }
              <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="getQuotation(a.id)">Get my quotation</button></div>
            }
          </div>

          @if (openQuote()) {
            <div class="card">
              <h2>2. Check that you understand the loan</h2>
              @if (understanding(); as u) {
                @if (u.completed) {
                  <p>
                    You answered {{ u.correctCount }} of {{ u.questionCount }} correctly.
                    @if (u.passed || u.staffCleared) { <app-badge [value]="'Pass'" /> } @else { A staff member will explain the loan to you. }
                  </p>
                } @else {
                  @for (q of u.questions; track q.id; let qi = $index) {
                    <fieldset class="question">
                      <legend>{{ q.id }}. {{ q.text }}</legend>
                      @for (o of q.options; track o; let oi = $index) {
                        <label class="option"><input type="radio" [name]="'q' + q.id" [checked]="answers()[qi] === oi" (change)="setAnswer(qi, oi)" /> {{ o }}</label>
                      }
                    </fieldset>
                  }
                  <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="submitAnswers(a.id)">Submit my answers</button></div>
                }
              } @else {
                <p class="muted">A few short questions about the loan you were quoted.</p>
                <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="startUnderstanding(a.id)">Start the questions</button></div>
              }
            </div>

            <div class="card">
              <h2>3. Sign your agreement</h2>
              @if (agreement(); as g) {
                <p>Agreement {{ g.agreementNumber }} <app-badge [value]="g.status" /> <span class="muted">document hash {{ g.documentHash.slice(0, 12) }}</span></p>
                <details><summary>Read the agreement</summary><pre class="document">{{ g.documentText }}</pre></details>
                @if (g.status === 'AwaitingSignature') {
                  <form [formGroup]="signForm" class="mt">
                    <div class="form-grid">
                      <div class="field">
                        <label for="method">How do you want to sign?</label>
                        <select id="method" formControlName="method">
                          <option value="AdvancedElectronic">Advanced electronic signature</option>
                          @if (auth.isAdmin()) { <option value="InPersonSimple">In person with a staff member</option> }
                        </select>
                        <span class="hint">A tick box or a typed name cannot sign this agreement.</span>
                      </div>
                      @if (signForm.value.method === 'InPersonSimple') {
                        <div class="field">
                          <label for="place">Place of signing</label>
                          <select id="place" formControlName="place">
                            <option value="Branch">Branch or office</option>
                            <option value="PrivateDwelling">Consumer's home (private dwelling)</option>
                            <option value="Workplace">Consumer's workplace</option>
                          </select>
                        </div>
                        <div class="field"><label for="loc">Address or name of the place</label><input id="loc" formControlName="location" /></div>
                        <div class="field"><label for="dev">Device</label><input id="dev" formControlName="device" /></div>
                        @if (signForm.value.place !== 'Branch') {
                          <div class="field wide">
                            <label for="exc">Why signing here is allowed</label>
                            <input id="exc" formControlName="exception" placeholder="For example: the consumer asked for this visit on 2 March" />
                            <span class="hint">An agreement cannot be concluded at a home or workplace unless the visit was arranged by the consumer or another exception in the Act applies. This is kept with the agreement.</span>
                          </div>
                        }
                      }
                    </div>
                    <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="sign(a.id)">Sign and take the loan</button></div>
                  </form>
                }
              } @else {
                <p class="muted">Available after you have passed the understanding check.</p>
                <div class="actions"><button class="btn" type="button" [disabled]="busy() || !understandingDone()" (click)="createAgreement(a.id)">Prepare my agreement</button></div>
              }
            </div>
          }
        }
        @if (a.loanId && agreement()?.status === 'Signed') {
          <div class="card">
            <h2>Your agreement</h2>
            <p>Agreement {{ agreement()!.agreementNumber }} was signed {{ agreement()!.signedAt | date: 'medium' }}. You can ask for one free replacement copy in the first year.</p>
            <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="copyAgreement(a.id)">Send me a copy</button></div>
          </div>
        }
      } @else if (error()) {
        <div class="alert error">{{ error() }}</div>
      } @else {
        <div class="empty">Loading…</div>
      }
    </div>
  `,
})
export class ApplicationDetail implements OnInit {
  private readonly api = inject(Api);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly auth = inject(AuthService);

  readonly id = input.required<string>();

  protected readonly application = signal<LoanApplication | null>(null);
  protected readonly product = signal<LoanProduct | null>(null);
  protected readonly assessments = signal<Assessment[]>([]);
  protected readonly decisions = signal<Decision[]>([]);
  protected readonly documents = signal<CustomerDocument[]>([]);
  protected readonly quotations = signal<Quotation[]>([]);
  protected readonly understanding = signal<Understanding | null>(null);
  protected readonly agreement = signal<Agreement | null>(null);
  protected readonly reasons = signal<ReasonRequest[]>([]);
  protected readonly answers = signal<number[]>([]);
  protected readonly insurance = signal<InsuranceCover>('None');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly latest = computed(() => this.assessments()[0] ?? null);
  protected readonly openQuote = computed(
    () => this.quotations().find((q) => q.status === 'Open' && q.expiresOn >= today()) ?? null,
  );
  protected readonly insuranceOffered = computed(() => this.product()?.creditLifeOffered ?? false);
  protected readonly understandingDone = computed(() => {
    const u = this.understanding();
    return !!u && u.completed && (u.passed === true || u.staffCleared === true);
  });
  protected readonly checklist = computed(() => {
    const docs = this.documents().filter((d) => d.status === 'Verified');
    const count = (type: string) => docs.filter((d) => d.type === type).length;
    const a = this.application();
    const income = a?.incomeType ?? 'Salaried';
    const incomeOk =
      income === 'Salaried' ? count('Payslip') >= 3 || count('BankStatement') >= 3
      : income === 'NonSalaried' ? count('ProofOfIncome') >= 3 || count('BankStatement') >= 3
      : count('BankStatement') >= 3 || count('FinancialStatement') >= 1;
    const incomeLabel =
      income === 'Salaried' ? 'Three payslips, or three bank statements with salary deposits'
      : income === 'NonSalaried' ? 'Three proofs of income, or three months of bank statements'
      : 'Three months of bank statements, or the latest financial statements';
    return [
      ...REQUIRED_DOCUMENT_TYPES.map((type) => ({
        label: `${type === 'IdDocument' ? 'Copy of identity document' : 'Proof of address'} ${count(type) > 0 ? 'verified' : 'not verified'}`,
        ok: count(type) > 0,
      })),
      { label: `${incomeLabel}: ${incomeOk ? 'verified' : 'not verified'}`, ok: incomeOk },
    ];
  });

  protected readonly reassessForm = this.fb.group({
    acceptLowerExpenses: [false],
    annexureACompleted: [false],
    lowerExpensesReason: [''],
  });
  protected readonly decisionForm = this.fb.group({ reason: ['', Validators.required] });
  protected readonly understandingForm = this.fb.group({ note: ['', Validators.required] });
  protected readonly signForm = this.fb.group({
    method: ['AdvancedElectronic' as 'AdvancedElectronic' | 'InPersonSimple'],
    place: ['Branch' as 'Branch' | 'PrivateDwelling' | 'Workplace'],
    location: [''],
    device: [''],
    exception: [''],
  });

  ngOnInit(): void {
    this.load();
  }

  protected canWithdraw(a: LoanApplication): boolean {
    return ['Draft', 'Submitted', 'UnderReview', 'Approved'].includes(a.status) && !a.loanId;
  }

  protected canReassess(a: LoanApplication): boolean {
    return this.auth.hasRole('Administrator', 'CreditOfficer') && ['UnderReview', 'Approved'].includes(a.status) && !a.loanId;
  }

  protected setAnswer(question: number, option: number): void {
    this.answers.update((current) => {
      const next = [...current];
      next[question] = option;
      return next;
    });
  }

  protected submit(): void {
    this.run(this.api.applicationAction(+this.id(), 'submit'), 'Application submitted and assessed.');
  }

  protected withdraw(): void {
    if (!confirm('Withdraw this application?')) return;
    this.run(this.api.applicationAction(+this.id(), 'withdraw'), 'Application withdrawn.');
  }

  protected reassess(id: number): void {
    const v = this.reassessForm.getRawValue();
    this.run(
      this.api.reassess(id, {
        acceptLowerExpenses: v.acceptLowerExpenses,
        annexureACompleted: v.annexureACompleted,
        lowerExpensesReason: blankToNull(v.lowerExpensesReason),
        notes: null,
      }),
      'Assessment run again.',
    );
  }

  protected decide(id: number, approved: boolean): void {
    if (this.decisionForm.invalid) {
      this.error.set('A reason is required.');
      return;
    }
    this.run(
      this.api.decideApplication(id, { approved, reason: this.decisionForm.getRawValue().reason.trim() }),
      approved ? 'Application approved.' : 'Application declined.',
    );
  }

  protected reviewUnderstanding(id: number, clear: boolean): void {
    if (this.understandingForm.invalid) {
      this.error.set('Record the outcome of the conversation.');
      return;
    }
    this.run(this.api.reviewUnderstanding(id, clear, this.understandingForm.getRawValue().note.trim()), 'Outcome recorded.');
  }

  protected getQuotation(id: number): void {
    this.run(this.api.createQuotation(id, this.insurance()), 'Your quotation is ready.');
  }

  protected startUnderstanding(id: number): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.understanding(id).subscribe({
      next: (u) => {
        this.understanding.set(u);
        this.busy.set(false);
      },
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.busy.set(false);
      },
    });
  }

  protected submitAnswers(id: number): void {
    const u = this.understanding();
    const answers = this.answers();
    if (!u || u.questions.some((_, i) => answers[i] === undefined)) {
      this.error.set('Answer every question.');
      return;
    }
    this.run(this.api.answerUnderstanding(id, u.questions.map((_, i) => answers[i])), 'Your answers were recorded.');
  }

  protected askReasons(id: number): void {
    this.run(this.api.requestReasons(id, null), 'Your request was received. We will send you the reason in writing.');
  }

  protected copyAgreement(id: number): void {
    this.run(this.api.agreementCopy(id), 'A copy of your agreement was sent to you.');
  }

  protected createAgreement(id: number): void {
    this.run(this.api.createAgreement(id), 'Your agreement is ready to read and sign.');
  }

  protected sign(id: number): void {
    const v = this.signForm.getRawValue();
    const inPerson = v.method === 'InPersonSimple';
    this.run(
      this.api.signAgreement(id, {
        method: v.method,
        location: inPerson ? blankToNull(v.location) : null,
        device: blankToNull(v.device) ?? navigator.userAgent.slice(0, 190),
        place: inPerson ? v.place : 'Remote',
        privateDwellingException: inPerson && v.place !== 'Branch' ? blankToNull(v.exception) : null,
      }),
      'Signed. Your loan has been created.',
    );
  }

  private run(call: Observable<unknown>, success: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => {
        this.message.set(success || null);
        this.busy.set(false);
        this.load();
      },
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.busy.set(false);
        this.load();
      },
    });
  }

  private load(): void {
    const id = +this.id();
    this.api
      .application(id)
      .pipe(
        switchMap((application) =>
          forkJoin({
            application: of(application),
            documents: this.api.documents(application.customerId),
            products: this.api.products(),
            quotations: this.api.quotations(id).pipe(catchError(() => of([] as Quotation[]))),
            agreement: this.api.agreement(id).pipe(catchError(() => of(null))),
            understanding: this.api.understandingStatus(id).pipe(catchError(() => of(null))),
            reasons: this.api.reasonsFor(id).pipe(catchError(() => of([] as ReasonRequest[]))),
            // Assessments and decisions hold income and credit bureau details, so only staff can read them.
            assessments: this.auth.isAdmin() ? this.api.assessments(id) : of([] as Assessment[]),
            decisions: this.auth.isAdmin() ? this.api.decisions(id) : of([] as Decision[]),
          }),
        ),
      )
      .subscribe({
        next: (data) => {
          this.application.set(data.application);
          this.documents.set(data.documents);
          this.product.set(data.products.find((p) => p.id === data.application.loanProductId) ?? null);
          this.quotations.set(data.quotations);
          this.agreement.set(data.agreement);
          this.assessments.set(data.assessments);
          this.decisions.set(data.decisions);
          this.understanding.set(data.understanding);
          this.reasons.set(data.reasons);
        },
        error: (e: unknown) => this.error.set(apiError(e)),
      });
  }
}
