import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_URL } from './config';
import {
  Agreement, AddressSource, ApplicationStatus, AssessRequest, Assessment, AuditChainResult, AuditLog, BusinessDayAdd, BusinessDayCount,
  ClauseHit, CollectionActivity, CollectionActivityRequest, Customer, CustomerDocument, CustomerRequest, DebtReviewSource,
  DebtReviewStatus, Decision, DecisionRequest, DeliveryChannel, DeliveryRecord, DocumentRequest, DocumentTemplate, Feature, Holiday,
  IdentityVerification, InsuranceCover, LendingStatus, Loan, LoanApplication, LoanApplicationRequest, LoanProduct,
  LoanProductRequest, LoanStatus, ModelCheck, ModelRequest, ModelRole, Monitoring, NoticeAddress, Obligation, ObligationRequest,
  ParameterOverview, ParameterProposal, Payment, PaymentRequest, ProhibitedInfo, PromiseStatus, Quotation, ReasonReport,
  ReasonRequest, Registration, RegistrationUpdate, RegulatoryParameter, Role, ScheduleRow, ScoringModel, Settlement,
  SignAgreementRequest, StaffUser, TemplateFieldsResponse, TemplateType, Understanding,
} from './models';

type Query = Record<string, string | number | boolean | null | undefined>;

@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  private url(path: string): string {
    return `${API_URL}/api/${path}`;
  }

  private params(query: Query): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== null && value !== undefined && value !== '') params = params.set(key, String(value));
    }
    return params;
  }

  // Customers
  customers(search?: string): Observable<Customer[]> {
    return this.http.get<Customer[]>(this.url('customers'), { params: this.params({ search }) });
  }
  customer(id: number): Observable<Customer> {
    return this.http.get<Customer>(this.url(`customers/${id}`));
  }
  createCustomer(body: CustomerRequest): Observable<Customer> {
    return this.http.post<Customer>(this.url('customers'), body);
  }
  updateCustomer(id: number, body: CustomerRequest): Observable<Customer> {
    return this.http.put<Customer>(this.url(`customers/${id}`), body);
  }
  deleteCustomer(id: number): Observable<void> {
    return this.http.delete<void>(this.url(`customers/${id}`));
  }

  // Customer documents
  documents(customerId: number): Observable<CustomerDocument[]> {
    return this.http.get<CustomerDocument[]>(this.url(`customers/${customerId}/documents`));
  }
  addDocument(customerId: number, body: DocumentRequest): Observable<CustomerDocument> {
    return this.http.post<CustomerDocument>(this.url(`customers/${customerId}/documents`), body);
  }
  reviewDocument(
    customerId: number, id: number, status: 'Verified' | 'Rejected', notes: string | null, documentedMonthlyIncome: number | null = null,
  ): Observable<CustomerDocument> {
    return this.http.post<CustomerDocument>(this.url(`customers/${customerId}/documents/${id}/review`), { status, notes, documentedMonthlyIncome });
  }
  deleteDocument(customerId: number, id: number): Observable<void> {
    return this.http.delete<void>(this.url(`customers/${customerId}/documents/${id}`));
  }

  // Loan products
  products(active?: boolean): Observable<LoanProduct[]> {
    return this.http.get<LoanProduct[]>(this.url('loan-products'), { params: this.params({ active }) });
  }
  createProduct(body: LoanProductRequest): Observable<LoanProduct> {
    return this.http.post<LoanProduct>(this.url('loan-products'), body);
  }
  updateProduct(id: number, body: LoanProductRequest): Observable<LoanProduct> {
    return this.http.put<LoanProduct>(this.url(`loan-products/${id}`), body);
  }
  deleteProduct(id: number): Observable<void> {
    return this.http.delete<void>(this.url(`loan-products/${id}`));
  }

  // Loan applications
  applications(filter: { customerId?: number; status?: ApplicationStatus | '' } = {}): Observable<LoanApplication[]> {
    return this.http.get<LoanApplication[]>(this.url('loan-applications'), { params: this.params(filter) });
  }
  application(id: number): Observable<LoanApplication> {
    return this.http.get<LoanApplication>(this.url(`loan-applications/${id}`));
  }
  createApplication(body: LoanApplicationRequest): Observable<LoanApplication> {
    return this.http.post<LoanApplication>(this.url('loan-applications'), body);
  }
  updateApplication(id: number, body: LoanApplicationRequest): Observable<LoanApplication> {
    return this.http.put<LoanApplication>(this.url(`loan-applications/${id}`), body);
  }
  applicationAction(id: number, action: 'submit' | 'withdraw'): Observable<LoanApplication> {
    return this.http.post<LoanApplication>(this.url(`loan-applications/${id}/${action}`), {});
  }
  decideApplication(id: number, body: DecisionRequest): Observable<LoanApplication> {
    return this.http.post<LoanApplication>(this.url(`loan-applications/${id}/decision`), body);
  }
  reassess(id: number, body: AssessRequest): Observable<LoanApplication> {
    return this.http.post<LoanApplication>(this.url(`loan-applications/${id}/assess`), body);
  }

  // Assessments and decisions (evidence)
  assessments(applicationId: number): Observable<Assessment[]> {
    return this.http.get<Assessment[]>(this.url(`loan-applications/${applicationId}/assessments`));
  }
  decisions(applicationId: number): Observable<Decision[]> {
    return this.http.get<Decision[]>(this.url(`loan-applications/${applicationId}/decisions`));
  }

  // Quotation, understanding and agreement
  createQuotation(applicationId: number, insurance: InsuranceCover): Observable<Quotation> {
    return this.http.post<Quotation>(this.url(`loan-applications/${applicationId}/quotation`), { insurance });
  }
  quotations(applicationId: number): Observable<Quotation[]> {
    return this.http.get<Quotation[]>(this.url(`loan-applications/${applicationId}/quotations`));
  }
  understanding(applicationId: number): Observable<Understanding> {
    return this.http.get<Understanding>(this.url(`loan-applications/${applicationId}/understanding`));
  }
  understandingStatus(applicationId: number): Observable<Understanding> {
    return this.http.get<Understanding>(this.url(`loan-applications/${applicationId}/understanding/status`));
  }
  answerUnderstanding(applicationId: number, answers: number[]): Observable<Understanding> {
    return this.http.post<Understanding>(this.url(`loan-applications/${applicationId}/understanding`), { answers });
  }
  reviewUnderstanding(applicationId: number, clear: boolean, note: string): Observable<Understanding> {
    return this.http.post<Understanding>(this.url(`loan-applications/${applicationId}/understanding/review`), { clear, note });
  }
  createAgreement(applicationId: number): Observable<Agreement> {
    return this.http.post<Agreement>(this.url(`loan-applications/${applicationId}/agreement`), {});
  }
  agreement(applicationId: number): Observable<Agreement> {
    return this.http.get<Agreement>(this.url(`loan-applications/${applicationId}/agreement`));
  }
  signAgreement(applicationId: number, body: SignAgreementRequest): Observable<Loan> {
    return this.http.post<Loan>(this.url(`loan-applications/${applicationId}/agreement/sign`), body);
  }

  // Customer compliance
  identityVerifications(customerId: number): Observable<IdentityVerification[]> {
    return this.http.get<IdentityVerification[]>(this.url(`customers/${customerId}/identity-verifications`));
  }
  verifyIdentity(customerId: number, method: string, result: 'Passed' | 'Failed', notes: string | null): Observable<IdentityVerification> {
    return this.http.post<IdentityVerification>(this.url(`customers/${customerId}/identity-verifications`), { method, result, notes });
  }
  setDebtReview(customerId: number, status: DebtReviewStatus, source: DebtReviewSource, date: string, reference: string | null): Observable<Customer> {
    return this.http.post<Customer>(this.url(`customers/${customerId}/debt-review`), { status, source, date, reference });
  }

  // Loans
  loans(filter: { customerId?: number; status?: LoanStatus | ''; inArrears?: boolean } = {}): Observable<Loan[]> {
    return this.http.get<Loan[]>(this.url('loans'), { params: this.params(filter) });
  }
  loan(id: number): Observable<Loan> {
    return this.http.get<Loan>(this.url(`loans/${id}`));
  }
  schedule(id: number): Observable<ScheduleRow[]> {
    return this.http.get<ScheduleRow[]>(this.url(`loans/${id}/schedule`));
  }
  setLoanStatus(id: number, status: LoanStatus, reason: string | null): Observable<Loan> {
    return this.http.post<Loan>(this.url(`loans/${id}/status`), { status, reason });
  }

  // Payments
  payments(loanId: number): Observable<Payment[]> {
    return this.http.get<Payment[]>(this.url('payments'), { params: this.params({ loanId }) });
  }
  payment(id: number): Observable<Payment> {
    return this.http.get<Payment>(this.url(`payments/${id}`));
  }
  createPayment(body: PaymentRequest): Observable<Payment> {
    return this.http.post<Payment>(this.url('payments'), body);
  }

  // Collections
  activities(loanId: number): Observable<CollectionActivity[]> {
    return this.http.get<CollectionActivity[]>(this.url('collection-activities'), { params: this.params({ loanId }) });
  }
  createActivity(body: CollectionActivityRequest): Observable<CollectionActivity> {
    return this.http.post<CollectionActivity>(this.url('collection-activities'), body);
  }
  setPromiseStatus(id: number, status: PromiseStatus): Observable<CollectionActivity> {
    return this.http.post<CollectionActivity>(this.url(`collection-activities/${id}/promise-status`), { status });
  }

  // Audit
  auditLogs(filter: { entityType?: string; entityId?: number | null; username?: string; action?: string; take?: number }): Observable<AuditLog[]> {
    return this.http.get<AuditLog[]>(this.url('audit-logs'), { params: this.params(filter) });
  }
  verifyAuditChain(): Observable<AuditChainResult> {
    return this.http.get<AuditChainResult>(this.url('audit-logs/verify'));
  }

  // Registration and the lending gate
  lendingStatus(): Observable<LendingStatus> {
    return this.http.get<LendingStatus>(this.url('registration/status'));
  }
  registration(): Observable<Registration> {
    return this.http.get<Registration>(this.url('registration'));
  }
  updateRegistration(body: RegistrationUpdate): Observable<Registration> {
    return this.http.put<Registration>(this.url('registration'), body);
  }
  setSandbox(enabled: boolean, reason: string): Observable<Registration> {
    return this.http.post<Registration>(this.url('registration/sandbox'), { enabled, reason });
  }
  setEmergencyStop(enabled: boolean, reason: string): Observable<Registration> {
    return this.http.post<Registration>(this.url('registration/emergency-stop'), { enabled, reason });
  }
  setAppliedOverride(enabled: boolean, legalAdvice: string | null): Observable<Registration> {
    return this.http.post<Registration>(this.url('registration/applied-override'), { enabled, legalAdvice });
  }

  // Regulatory parameters
  parameters(asAt?: string): Observable<ParameterOverview> {
    return this.http.get<ParameterOverview>(this.url('regulatory-parameters'), { params: this.params({ asAt }) });
  }
  pendingParameters(): Observable<RegulatoryParameter[]> {
    return this.http.get<RegulatoryParameter[]>(this.url('regulatory-parameters/pending'));
  }
  parameterHistory(key: string): Observable<RegulatoryParameter[]> {
    return this.http.get<RegulatoryParameter[]>(this.url(`regulatory-parameters/${encodeURIComponent(key)}/history`));
  }
  proposeParameter(body: ParameterProposal): Observable<RegulatoryParameter> {
    return this.http.post<RegulatoryParameter>(this.url('regulatory-parameters/propose'), body);
  }
  reviewParameter(id: number, decision: 'approve' | 'reject', note: string | null): Observable<RegulatoryParameter> {
    return this.http.post<RegulatoryParameter>(this.url(`regulatory-parameters/${id}/${decision}`), { note });
  }

  // Compliance calendar, holidays and business days
  obligations(): Observable<Obligation[]> {
    return this.http.get<Obligation[]>(this.url('compliance/obligations'));
  }
  createObligation(body: ObligationRequest): Observable<Obligation> {
    return this.http.post<Obligation>(this.url('compliance/obligations'), body);
  }
  updateObligation(id: number, body: ObligationRequest): Observable<Obligation> {
    return this.http.put<Obligation>(this.url(`compliance/obligations/${id}`), body);
  }
  holidays(year: number): Observable<Holiday[]> {
    return this.http.get<Holiday[]>(this.url('public-holidays'), { params: this.params({ year }) });
  }
  addHoliday(date: string, name: string): Observable<Holiday> {
    return this.http.post<Holiday>(this.url('public-holidays'), { date, name });
  }
  removeHoliday(id: number): Observable<void> {
    return this.http.delete<void>(this.url(`public-holidays/${id}`));
  }
  addBusinessDays(from: string, days: number): Observable<BusinessDayAdd> {
    return this.http.get<BusinessDayAdd>(this.url('business-days/add'), { params: this.params({ from, days }) });
  }
  countBusinessDays(from: string, to: string): Observable<BusinessDayCount> {
    return this.http.get<BusinessDayCount>(this.url('business-days/count'), { params: this.params({ from, to }) });
  }

  // Governance, templates, reasons and delivery
  features(): Observable<Feature[]> {
    return this.http.get<Feature[]>(this.url('governance/features'));
  }
  prohibited(): Observable<ProhibitedInfo> {
    return this.http.get<ProhibitedInfo>(this.url('governance/prohibited'));
  }
  checkModel(body: ModelRequest): Observable<ModelCheck> {
    return this.http.post<ModelCheck>(this.url('governance/models/check'), body);
  }
  models(): Observable<ScoringModel[]> {
    return this.http.get<ScoringModel[]>(this.url('governance/models'));
  }
  createModel(body: ModelRequest): Observable<ScoringModel> {
    return this.http.post<ScoringModel>(this.url('governance/models'), body);
  }
  approveModel(id: number, role: ModelRole, note: string | null): Observable<ScoringModel> {
    return this.http.post<ScoringModel>(this.url(`governance/models/${id}/approve`), { role, note });
  }
  retireModel(id: number): Observable<ScoringModel> {
    return this.http.post<ScoringModel>(this.url(`governance/models/${id}/retire`), {});
  }
  monitoring(): Observable<Monitoring> {
    return this.http.get<Monitoring>(this.url('governance/monitoring'));
  }

  templateFields(): Observable<TemplateFieldsResponse> {
    return this.http.get<TemplateFieldsResponse>(this.url('templates/fields'));
  }
  templates(): Observable<DocumentTemplate[]> {
    return this.http.get<DocumentTemplate[]>(this.url('templates'));
  }
  createTemplate(body: { type: TemplateType; language: string; name: string; body: string }): Observable<DocumentTemplate> {
    return this.http.post<DocumentTemplate>(this.url('templates'), body);
  }
  approveTemplate(id: number, plainLanguage: boolean[], effectiveFrom: string, note: string | null): Observable<DocumentTemplate> {
    return this.http.post<DocumentTemplate>(this.url(`templates/${id}/approve`), { plainLanguage, effectiveFrom, note });
  }
  retireTemplate(id: number): Observable<DocumentTemplate> {
    return this.http.post<DocumentTemplate>(this.url(`templates/${id}/retire`), {});
  }
  screenText(text: string): Observable<ClauseHit[]> {
    return this.http.post<ClauseHit[]>(this.url('templates/screen'), { text });
  }

  requestReasons(applicationId: number, via: string | null): Observable<ReasonRequest> {
    return this.http.post<ReasonRequest>(this.url(`loan-applications/${applicationId}/reason-requests`), { via });
  }
  reasonsFor(applicationId: number): Observable<ReasonRequest[]> {
    return this.http.get<ReasonRequest[]>(this.url(`loan-applications/${applicationId}/reason-requests`));
  }
  reasonQueue(): Observable<ReasonRequest[]> {
    return this.http.get<ReasonRequest[]>(this.url('reason-requests'));
  }
  reasonReport(): Observable<ReasonReport> {
    return this.http.get<ReasonReport>(this.url('reason-requests/report'));
  }
  generateReasonLetter(id: number): Observable<ReasonRequest> {
    return this.http.post<ReasonRequest>(this.url(`reason-requests/${id}/letter`), {});
  }
  deliverReasonLetter(id: number, proof: string | null, channel: DeliveryChannel | null): Observable<ReasonRequest> {
    return this.http.post<ReasonRequest>(this.url(`reason-requests/${id}/deliver`), { proof, channel });
  }

  deliveries(customerId: number): Observable<DeliveryRecord[]> {
    return this.http.get<DeliveryRecord[]>(this.url(`customers/${customerId}/deliveries`));
  }
  noticeAddresses(customerId: number): Observable<NoticeAddress[]> {
    return this.http.get<NoticeAddress[]>(this.url(`customers/${customerId}/notice-addresses`));
  }
  addNoticeAddress(customerId: number, address: string, source: AddressSource): Observable<NoticeAddress> {
    return this.http.post<NoticeAddress>(this.url(`customers/${customerId}/notice-addresses`), { address, source });
  }
  agreementCopy(applicationId: number): Observable<DeliveryRecord> {
    return this.http.post<DeliveryRecord>(this.url(`loan-applications/${applicationId}/agreement/copy`), {});
  }
  settlement(loanId: number): Observable<Settlement> {
    return this.http.get<Settlement>(this.url(`loans/${loanId}/settlement`));
  }

  // Staff users and roles
  users(): Observable<StaffUser[]> {
    return this.http.get<StaffUser[]>(this.url('users'));
  }
  createStaffUser(username: string, password: string, role: Role, access: { accessExpiresAt?: string | null; accessReason?: string | null } = {}): Observable<StaffUser> {
    return this.http.post<StaffUser>(this.url('users'), { username, password, role, ...access });
  }
  changeUserRole(id: number, role: Role): Observable<StaffUser> {
    return this.http.put<StaffUser>(this.url(`users/${id}/role`), { role });
  }
  setUserAccess(id: number, accessExpiresAt: string | null, reason: string): Observable<StaffUser> {
    return this.http.put<StaffUser>(this.url(`users/${id}/access`), { accessExpiresAt, reason });
  }
  revokeUserAccess(id: number, reason: string): Observable<StaffUser> {
    return this.http.post<StaffUser>(this.url(`users/${id}/revoke-access`), { reason });
  }

  // Modules 6 to 9 share these; each page keeps its own typed calls.
  getJson<T>(path: string, query: Query = {}): Observable<T> {
    return this.http.get<T>(this.url(path), { params: this.params(query) });
  }
  postJson<T>(path: string, body: unknown = {}): Observable<T> {
    return this.http.post<T>(this.url(path), body);
  }
  putJson<T>(path: string, body: unknown = {}): Observable<T> {
    return this.http.put<T>(this.url(path), body);
  }
  // Exports and the stored certificate come back as files.
  getBlob(path: string, query: Query = {}): Observable<Blob> {
    return this.http.get(this.url(path), { params: this.params(query), responseType: 'blob' });
  }
  upload<T>(path: string, body: FormData): Observable<T> {
    return this.http.post<T>(this.url(path), body);
  }
}
