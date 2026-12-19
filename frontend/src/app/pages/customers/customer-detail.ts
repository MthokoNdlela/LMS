import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { forkJoin, of } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError, apiErrorFromBlob } from '../../core/errors';
import { blankToNull, today } from '../../core/format';
import {
  Customer, CustomerDocument, DEBT_REVIEW_SOURCES, DEBT_REVIEW_STATUSES, DOCUMENT_TYPES, DebtReviewSource, DebtReviewStatus,
  DeliveryRecord, IdentityVerification, Loan, LoanApplication, NoticeAddress,
} from '../../core/models';
import { Badge } from '../../shared/badge';
import { HumanizePipe } from '../../shared/humanize.pipe';

@Component({
  selector: 'app-customer-detail',
  imports: [RouterLink, ReactiveFormsModule, DatePipe, DecimalPipe, Badge, HumanizePipe],
  template: `
    <div class="page">
      @if (customer(); as c) {
        <div class="page-header">
          <h1>{{ c.firstName }} {{ c.lastName }}</h1>
          <span class="spacer"></span>
          <a class="btn primary" routerLink="/applications/new" [queryParams]="{ customerId: c.id }">New application</a>
          <a class="btn" [routerLink]="['/customers', c.id, 'edit']">Edit</a>
          @if (auth.isAdmin()) { <button class="btn danger" type="button" (click)="remove(c)">Delete</button> }
        </div>

        @if (error()) { <div class="alert error">{{ error() }}</div> }

        <div class="card">
          <h2>Details</h2>
          <dl class="details">
            <dt>Email</dt><dd>{{ c.email }}</dd>
            <dt>Phone</dt><dd>{{ c.phone || '-' }}</dd>
            <dt>Date of birth</dt><dd>{{ c.dateOfBirth | date: 'mediumDate' }}</dd>
            <dt>National ID</dt><dd>{{ c.nationalIdNumber }}</dd>
            <dt>Address</dt>
            <dd>{{ c.addressLine1 }}@if (c.addressLine2) {, {{ c.addressLine2 }}}, {{ c.city }}, {{ c.postalCode }}</dd>
            <dt>Customer since</dt><dd>{{ c.createdAt | date: 'medium' }}</dd>
            <dt>Employment</dt><dd>{{ c.employment | humanize }}{{ c.employerName ? ', ' + c.employerName : '' }}</dd>
            <dt>Documents sent</dt><dd>{{ c.preferredLanguage.toUpperCase() }} via {{ c.preferredDelivery | humanize }}</dd>
            <dt>Debt review</dt>
            <dd>
              <app-badge [value]="c.debtReviewStatus" />
              @if (c.debtReviewDate) { <span class="muted">{{ c.debtReviewDate }} ({{ c.debtReviewSource | humanize }})</span> }
            </dd>
          </dl>
        </div>

        @if (auth.isAdmin()) {
          <div class="card">
            <h2>Identity verification</h2>
            <p class="muted">Proof of identification only. We keep a copy or a check result, never the original document, a bank card or a PIN. Every view is logged.</p>
            @if (verifications().length === 0) {
              <div class="empty">Not verified yet. A credit officer must verify identity before an application can be approved.</div>
            } @else {
              <table class="table">
                <thead><tr><th>When</th><th>Method</th><th>Result</th><th>By</th></tr></thead>
                <tbody>
                  @for (v of verifications(); track v.id) {
                    <tr>
                      <td class="nowrap">{{ v.verifiedAt | date: 'medium' }}</td>
                      <td>{{ v.method }}<div class="muted">{{ v.notes }}</div></td>
                      <td><app-badge [value]="v.result === 'Passed' ? 'Pass' : 'Fail'" /></td>
                      <td>{{ v.verifiedBy }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            }
            @if (canVerify()) {
              <form [formGroup]="idForm" (ngSubmit)="verifyIdentity(c.id)" class="mt">
                <div class="form-grid">
                  <div class="field"><label for="idMethod">Method</label><input id="idMethod" formControlName="method" placeholder="Home Affairs check, ID copy against selfie…" /></div>
                  <div class="field">
                    <label for="idResult">Result</label>
                    <select id="idResult" formControlName="result"><option value="Passed">Passed</option><option value="Failed">Failed</option></select>
                  </div>
                  <div class="field wide"><label for="idNotes">Notes</label><input id="idNotes" formControlName="notes" /></div>
                </div>
                <div class="actions"><button class="btn primary" type="submit">Record verification</button></div>
              </form>
            }
          </div>

          <div class="card">
            <h2>Documents sent and address for notices</h2>
            <p class="muted">
              Legal notices go to the address in the agreement, or the latest address the consumer gave in writing or by email.
              @if (addresses()[0]; as a) { <br />Current address for notices: <strong>{{ a.address }}</strong> ({{ a.source | humanize }}, {{ a.recordedAt | date: 'mediumDate' }}). }
            </p>
            @if (deliveries().length === 0) {
              <div class="empty">Nothing has been sent yet.</div>
            } @else {
              <table class="table">
                <thead><tr><th>When</th><th>Document</th><th>Channel</th><th>Proof of delivery</th></tr></thead>
                <tbody>
                  @for (d of deliveries(); track d.id) {
                    <tr>
                      <td class="nowrap">{{ d.sentAt | date: 'medium' }}</td>
                      <td>{{ d.documentType | humanize }}{{ d.isReplacementCopy ? ' (replacement copy)' : '' }}</td>
                      <td>{{ d.channel | humanize }}</td>
                      <td class="muted">{{ d.proof }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            }
            <form [formGroup]="addressForm" (ngSubmit)="addAddress(c.id)" class="mt">
              <div class="form-grid">
                <div class="field wide"><label for="addr">New address for notices</label><input id="addr" formControlName="address" /></div>
                <div class="field">
                  <label for="asrc">How the consumer told us</label>
                  <select id="asrc" formControlName="source"><option value="WrittenRequest">In writing</option><option value="Email">By email</option></select>
                </div>
              </div>
              <div class="actions"><button class="btn" type="submit">Record the new address</button></div>
            </form>
          </div>

          <div class="card">
            <h2>Debt review</h2>
            <p class="muted">
              Record a Form 17.1 or 17.2 notice from a debt counsellor, or a Form 19 clearance certificate. While the status is applied, under review or re-arranged,
              no new loan can be approved.
            </p>
            @if (canVerify()) {
              <form [formGroup]="reviewForm" (ngSubmit)="saveDebtReview(c.id)">
                <div class="form-grid">
                  <div class="field">
                    <label for="drStatus">Status</label>
                    <select id="drStatus" formControlName="status">@for (s of debtStatuses; track s) { <option [value]="s">{{ s | humanize }}</option> }</select>
                  </div>
                  <div class="field">
                    <label for="drSource">Source</label>
                    <select id="drSource" formControlName="source">@for (s of debtSources; track s) { <option [value]="s">{{ s | humanize }}</option> }</select>
                  </div>
                  <div class="field"><label for="drDate">Date of the notice</label><input id="drDate" type="date" formControlName="date" /></div>
                  <div class="field"><label for="drRef">Reference</label><input id="drRef" formControlName="reference" /></div>
                </div>
                <div class="actions"><button class="btn primary" type="submit">Save debt review status</button></div>
              </form>
            }
          </div>
        }

        <div class="card">
          <h2>Documents</h2>
          <p class="muted">
            Only metadata is stored. Approval needs a verified ID copy, proof of address, and the income evidence for the type of income
            (three payslips, or three months of bank statements, and so on).
          </p>
          @if (documents().length === 0) {
            <div class="empty">No documents yet.</div>
          } @else {
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Type</th><th>File</th><th>Reference</th><th>Status</th><th>Reviewed</th><th></th></tr></thead>
                <tbody>
                  @for (d of documents(); track d.id) {
                    <tr>
                      <td>{{ d.type | humanize }}</td>
                      <td>{{ d.fileName }}</td>
                      <td class="muted">{{ d.storageReference }}</td>
                      <td>
                        <app-badge [value]="d.status" />
                        @if (d.reviewNotes) { <div class="muted">{{ d.reviewNotes }}</div> }
                        @if (d.documentedMonthlyIncome) { <div class="muted">Shows R{{ d.documentedMonthlyIncome | number: '1.2-2' }} a month</div> }
                      </td>
                      <td class="nowrap">@if (d.reviewedAt) { {{ d.reviewedAt | date: 'short' }}{{ d.reviewedBy ? ' by ' + d.reviewedBy : '' }} }</td>
                      <td class="right nowrap">
                        @if (d.status === 'Pending' && canVerify()) {
                          @if (isIncomeDocument(d)) {
                            <input type="number" class="inline" style="width: 150px" placeholder="Gross income shown" [formControl]="documentedIncome" />
                          }
                          <button class="btn sm good" type="button" (click)="review(d, 'Verified')">Verify</button>
                          <button class="btn sm danger" type="button" (click)="startReject(d)">Reject</button>
                        }
                        @if (d.hasContent) {
                          <button class="btn sm" type="button" (click)="downloadDocument(d)">Download</button>
                        }
                        @if (d.status !== 'Verified') {
                          <button class="btn sm" type="button" (click)="removeDocument(d)">Delete</button>
                        }
                      </td>
                    </tr>
                    @if (rejectingId() === d.id) {
                      <tr>
                        <td colspan="6">
                          <div class="row">
                            <input style="max-width: 360px" placeholder="Reason for rejection" [formControl]="rejectNotes" />
                            <button class="btn sm danger" type="button" (click)="review(d, 'Rejected')">Confirm reject</button>
                            <button class="btn sm" type="button" (click)="rejectingId.set(null)">Cancel</button>
                          </div>
                        </td>
                      </tr>
                    }
                  }
                </tbody>
              </table>
            </div>
          }

          <h3>Upload a file</h3>
          <p class="muted">PDF, PNG or JPEG, up to 5 MB. The file type is checked and the file is scanned before it is kept. Staff review it before it counts as evidence.</p>
          <div class="row">
            <select #upType aria-label="Document type">
              @for (t of documentTypes; track t) { <option [value]="t">{{ t | humanize }}</option> }
            </select>
            <input #upFile type="file" accept=".pdf,.png,.jpg,.jpeg" aria-label="File to upload" />
            <button class="btn" type="button" (click)="uploadDocument(c.id, upType.value, upFile)">Upload</button>
          </div>

          <h3>Add document</h3>
          <form [formGroup]="docForm" (ngSubmit)="addDocument(c.id)">
            <div class="form-grid">
              <div class="field">
                <label for="docType">Type</label>
                <select id="docType" formControlName="type">
                  @for (t of documentTypes; track t) { <option [value]="t">{{ t | humanize }}</option> }
                </select>
              </div>
              <div class="field"><label for="docFile">File name</label><input id="docFile" formControlName="fileName" placeholder="id-card.pdf" /></div>
              <div class="field"><label for="docRef">Storage reference</label><input id="docRef" formControlName="storageReference" placeholder="blob://documents/…" /></div>
            </div>
            <div class="actions"><button class="btn primary" type="submit">Add document</button></div>
          </form>
        </div>

        @if (canVerify()) {
          <div class="card">
            <h2>Waiting period after a decline</h2>
            <p class="muted">After a decline a person must wait before applying again on the website. If there is a good reason, you can waive the wait once. It is recorded with your name and reason.</p>
            @if (waiverMessage()) { <div class="alert success" role="status">{{ waiverMessage() }}</div> }
            <div class="row">
              <input #waiverReason class="grow" placeholder="Why is the waiting period being waived? (at least 10 characters)" aria-label="Reason for waiving the waiting period" />
              <button class="btn" type="button" (click)="waive(c.id, waiverReason.value)">Waive the waiting period</button>
            </div>
          </div>
        }

        <div class="grid two">
          <div class="card">
            <h2>Applications</h2>
            @if (applications().length === 0) {
              <div class="empty">No applications.</div>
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
            <h2>Loans</h2>
            @if (loans().length === 0) {
              <div class="empty">No loans.</div>
            } @else {
              <table class="table">
                <thead><tr><th>Loan</th><th class="num">Outstanding</th><th>Status</th></tr></thead>
                <tbody>
                  @for (l of loans(); track l.id) {
                    <tr>
                      <td><a [routerLink]="['/loans', l.id]">{{ l.loanNumber }}</a></td>
                      <td class="num">{{ l.totalOutstanding | number: '1.2-2' }}</td>
                      <td><app-badge [value]="l.status" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        </div>
      } @else if (error()) {
        <div class="alert error">{{ error() }}</div>
      } @else {
        <div class="empty">Loading…</div>
      }
    </div>
  `,
})
export class CustomerDetail implements OnInit {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);

  readonly id = input.required<string>();

  protected readonly documentTypes = DOCUMENT_TYPES;
  protected readonly debtStatuses = DEBT_REVIEW_STATUSES;
  protected readonly debtSources = DEBT_REVIEW_SOURCES;
  protected readonly customer = signal<Customer | null>(null);
  protected readonly documents = signal<CustomerDocument[]>([]);
  protected readonly applications = signal<LoanApplication[]>([]);
  protected readonly loans = signal<Loan[]>([]);
  protected readonly verifications = signal<IdentityVerification[]>([]);
  protected readonly deliveries = signal<DeliveryRecord[]>([]);
  protected readonly addresses = signal<NoticeAddress[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly rejectingId = signal<number | null>(null);

  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly rejectNotes = this.fb.control('');
  protected readonly documentedIncome = this.fb.control<number | null>(null);
  protected readonly docForm = this.fb.group({
    type: ['IdDocument' as (typeof DOCUMENT_TYPES)[number], Validators.required],
    fileName: ['', Validators.required],
    storageReference: ['', Validators.required],
  });
  protected readonly idForm = this.fb.group({
    method: ['', Validators.required],
    result: ['Passed' as 'Passed' | 'Failed'],
    notes: [''],
  });
  protected readonly addressForm = this.fb.group({
    address: ['', Validators.required],
    source: ['WrittenRequest' as 'WrittenRequest' | 'Email'],
  });
  protected readonly reviewForm = this.fb.group({
    status: ['UnderReview' as DebtReviewStatus],
    source: ['Form17Point1Notice' as DebtReviewSource],
    date: [today(), Validators.required],
    reference: [''],
  });

  protected readonly waiverMessage = signal<string | null>(null);

  protected waive(customerId: number, reason: string): void {
    this.error.set(null);
    this.waiverMessage.set(null);
    this.api.postJson(`journey-staff/customers/${customerId}/reapply-waiver`, { reason }).subscribe({
      next: () => this.waiverMessage.set('The waiting period is waived for this person\'s next application.'),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected canVerify(): boolean {
    return this.auth.hasRole('Administrator', 'CreditOfficer');
  }

  protected isIncomeDocument(d: CustomerDocument): boolean {
    return d.type === 'Payslip' || d.type === 'BankStatement' || d.type === 'ProofOfIncome' || d.type === 'FinancialStatement';
  }

  ngOnInit(): void {
    const id = +this.id();
    forkJoin({
      customer: this.api.customer(id),
      documents: this.api.documents(id),
      applications: this.api.applications({ customerId: id }),
      loans: this.api.loans({ customerId: id }),
      verifications: this.auth.isAdmin() ? this.api.identityVerifications(id) : of([] as IdentityVerification[]),
      deliveries: this.api.deliveries(id),
      addresses: this.api.noticeAddresses(id),
    }).subscribe({
      next: (data) => {
        this.customer.set(data.customer);
        this.documents.set(data.documents);
        this.applications.set(data.applications);
        this.loans.set(data.loans);
        this.verifications.set(data.verifications);
        this.deliveries.set(data.deliveries);
        this.addresses.set(data.addresses);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected addAddress(customerId: number): void {
    if (this.addressForm.invalid) return;
    const v = this.addressForm.getRawValue();
    this.api.addNoticeAddress(customerId, v.address.trim(), v.source).subscribe({
      next: () => {
        this.addressForm.reset({ address: '', source: v.source });
        this.api.noticeAddresses(customerId).subscribe((a) => this.addresses.set(a));
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected verifyIdentity(customerId: number): void {
    if (this.idForm.invalid) {
      this.error.set('Say how the identity was verified.');
      return;
    }
    const v = this.idForm.getRawValue();
    this.api.verifyIdentity(customerId, v.method.trim(), v.result, blankToNull(v.notes)).subscribe({
      next: () => {
        this.idForm.reset({ method: '', result: 'Passed', notes: '' });
        this.error.set(null);
        this.api.identityVerifications(customerId).subscribe((list) => this.verifications.set(list));
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected saveDebtReview(customerId: number): void {
    const v = this.reviewForm.getRawValue();
    this.api.setDebtReview(customerId, v.status, v.source, v.date, blankToNull(v.reference)).subscribe({
      next: (c) => {
        this.customer.set(c);
        this.error.set(null);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected addDocument(customerId: number): void {
    if (this.docForm.invalid) {
      this.docForm.markAllAsTouched();
      this.error.set('Document type, file name and storage reference are required.');
      return;
    }

    const value = this.docForm.getRawValue();
    this.api.addDocument(customerId, { ...value, contentType: null }).subscribe({
      next: () => {
        this.docForm.patchValue({ fileName: '', storageReference: '' });
        this.docForm.markAsUntouched();
        this.refreshDocuments(customerId);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected startReject(document: CustomerDocument): void {
    this.rejectNotes.reset('');
    this.rejectingId.set(document.id);
  }

  protected review(document: CustomerDocument, status: 'Verified' | 'Rejected'): void {
    const notes = status === 'Rejected' ? blankToNull(this.rejectNotes.value) : null;
    const income = status === 'Verified' && this.isIncomeDocument(document) ? this.documentedIncome.value : null;
    this.api.reviewDocument(document.customerId, document.id, status, notes, income).subscribe({
      next: () => {
        this.rejectingId.set(null);
        this.documentedIncome.reset(null);
        this.refreshDocuments(document.customerId);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected downloadDocument(document: CustomerDocument): void {
    this.api.getBlob(`customers/${document.customerId}/documents/${document.id}/content`).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = window.document.createElement('a');
        a.href = url;
        a.download = document.fileName;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: (e: unknown) => void apiErrorFromBlob(e).then((m) => this.error.set(m)),
    });
  }

  protected uploadDocument(customerId: number, type: string, input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) { this.error.set('Choose a file first.'); return; }
    if (file.size > 5 * 1024 * 1024) { this.error.set('That file is larger than 5 MB.'); return; }
    const body = new FormData();
    body.append('type', type);
    body.append('file', file, file.name);
    this.api.upload<CustomerDocument>(`customers/${customerId}/documents/upload`, body).subscribe({
      next: () => { input.value = ''; this.refreshDocuments(customerId); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected removeDocument(document: CustomerDocument): void {
    if (!confirm(`Delete ${document.fileName}?`)) return;
    this.api.deleteDocument(document.customerId, document.id).subscribe({
      next: () => this.refreshDocuments(document.customerId),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected remove(customer: Customer): void {
    if (!confirm(`Delete ${customer.firstName} ${customer.lastName}?`)) return;
    this.api.deleteCustomer(customer.id).subscribe({
      next: () => void this.router.navigate(['/customers']),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private refreshDocuments(customerId: number): void {
    this.error.set(null);
    this.api.documents(customerId).subscribe({
      next: (documents) => this.documents.set(documents),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }
}
