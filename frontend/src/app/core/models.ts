export type ApplicationStatus = 'Draft' | 'Submitted' | 'UnderReview' | 'Approved' | 'Declined' | 'Withdrawn';
export type LoanStatus = 'Active' | 'Settled' | 'Defaulted' | 'WrittenOff';
export type DocumentType = 'IdDocument' | 'ProofOfAddress' | 'ProofOfIncome' | 'Payslip' | 'BankStatement' | 'FinancialStatement' | 'Other';
export type DocumentStatus = 'Pending' | 'Verified' | 'Rejected';
export type AffordabilityOutcome = 'Pass' | 'Refer' | 'Fail';
export type PaymentMethod = 'Eft' | 'DebitOrder' | 'Card' | 'Cash';
export type ActivityType = 'Reminder' | 'Call' | 'Sms' | 'Email' | 'ArrearsNotice' | 'PromiseToPay' | 'Note';
export type PromiseStatus = 'Open' | 'Kept' | 'Broken';
export type InstallmentStatus = 'Pending' | 'PartiallyPaid' | 'Paid';
export type Role =
  | 'Administrator'
  | 'ComplianceOfficer'
  | 'CreditOfficer'
  | 'CollectionsAgent'
  | 'Finance'
  | 'Auditor'
  | 'Applicant';
export const STAFF_ROLES: Role[] = ['Administrator', 'ComplianceOfficer', 'CreditOfficer', 'CollectionsAgent', 'Finance', 'Auditor'];

export type LendingMode = 'Blocked' | 'Sandbox' | 'Production';
export type RegistrationStatus = 'NotApplied' | 'Applied' | 'Registered' | 'StoppedByRegulator';
export const REGISTRATION_STATUSES: RegistrationStatus[] = ['NotApplied', 'Applied', 'Registered', 'StoppedByRegulator'];
export type ParameterValueType = 'Decimal' | 'Integer' | 'Boolean' | 'Text' | 'Json';
export type VerificationStatus = 'Verified' | 'Reported' | 'Confirm' | 'ToBeSet';
export const VERIFICATION_STATUSES: VerificationStatus[] = ['Verified', 'Reported', 'Confirm', 'ToBeSet'];
export type ParameterStatus = 'PendingApproval' | 'Approved' | 'Rejected';
export type ObligationFrequency = 'OneOff' | 'Monthly' | 'Quarterly' | 'Annual';
export const OBLIGATION_FREQUENCIES: ObligationFrequency[] = ['OneOff', 'Monthly', 'Quarterly', 'Annual'];
export type ObligationStatus = 'ToConfirm' | 'Open' | 'Submitted' | 'NotApplicable';
export const OBLIGATION_STATUSES: ObligationStatus[] = ['ToConfirm', 'Open', 'Submitted', 'NotApplicable'];

export const APPLICATION_STATUSES: ApplicationStatus[] = ['Draft', 'Submitted', 'UnderReview', 'Approved', 'Declined', 'Withdrawn'];
export const LOAN_STATUSES: LoanStatus[] = ['Active', 'Settled', 'Defaulted', 'WrittenOff'];
export const DOCUMENT_TYPES: DocumentType[] = ['IdDocument', 'ProofOfAddress', 'Payslip', 'BankStatement', 'ProofOfIncome', 'FinancialStatement', 'Other'];
export const REQUIRED_DOCUMENT_TYPES: DocumentType[] = ['IdDocument', 'ProofOfAddress'];

export type EmploymentStatus = 'Employed' | 'SelfEmployed' | 'Unemployed' | 'Other';
export const EMPLOYMENT_STATUSES: EmploymentStatus[] = ['Employed', 'SelfEmployed', 'Unemployed', 'Other'];
export type DeliveryChannel = 'Email' | 'Sms' | 'Post' | 'InPerson' | 'WebPage';
export const DELIVERY_CHANNELS: DeliveryChannel[] = ['Email', 'Sms', 'Post', 'InPerson', 'WebPage'];
export type DebtReviewStatus = 'None' | 'Applied' | 'UnderReview' | 'Rearranged' | 'Cleared';
export const DEBT_REVIEW_STATUSES: DebtReviewStatus[] = ['None', 'Applied', 'UnderReview', 'Rearranged', 'Cleared'];
export type DebtReviewSource = 'CustomerDeclaration' | 'Form17Point1Notice' | 'Form17Point2Notice' | 'BureauData' | 'CourtOrder' | 'Form19Clearance';
export const DEBT_REVIEW_SOURCES: DebtReviewSource[] = ['Form17Point1Notice', 'Form17Point2Notice', 'CourtOrder', 'BureauData', 'Form19Clearance'];
export type IncomeType = 'Salaried' | 'NonSalaried' | 'SelfEmployed';
export const INCOME_TYPES: IncomeType[] = ['Salaried', 'NonSalaried', 'SelfEmployed'];
export type AffordabilityResult = 'Pass' | 'Refer' | 'Fail';
export type TestResult = 'Pass' | 'Fail' | 'InsufficientInformation';
export type DecisionOutcome = 'Approved' | 'Declined' | 'Referred';
export type RuleResult = 'Pass' | 'Refer' | 'Decline';
export type InsuranceCover = 'None' | 'Life' | 'LifeAndDisability';
export type QuotationStatus = 'Open' | 'Accepted' | 'Expired' | 'Superseded';
export type AgreementStatus = 'AwaitingSignature' | 'Signed' | 'Cancelled';
export type VerificationResult = 'Passed' | 'Failed';
export const PAYMENT_METHODS: PaymentMethod[] = ['Eft', 'DebitOrder', 'Card', 'Cash'];
export const ACTIVITY_TYPES: ActivityType[] = ['Reminder', 'Call', 'Sms', 'Email', 'ArrearsNotice', 'PromiseToPay', 'Note'];

export interface AuthResponse {
  token: string;
  expiresAt: string;
  username: string;
  role: Role;
}

export interface Me {
  id: number;
  username: string;
  role: Role;
  customerId: number | null;
}

export interface CustomerRequest {
  firstName: string;
  lastName: string;
  email: string;
  phone: string | null;
  dateOfBirth: string;
  nationalIdNumber: string;
  addressLine1: string;
  addressLine2: string | null;
  city: string;
  postalCode: string;
  employment: EmploymentStatus;
  employerName: string | null;
  preferredLanguage: string;
  preferredDelivery: DeliveryChannel;
}

export interface Customer extends CustomerRequest {
  id: number;
  debtReviewStatus: DebtReviewStatus;
  debtReviewDate: string | null;
  debtReviewSource: DebtReviewSource | null;
  createdAt: string;
  updatedAt: string | null;
}

export interface IdentityVerification {
  id: number;
  customerId: number;
  method: string;
  result: VerificationResult;
  verifiedBy: string;
  verifiedAt: string;
  notes: string | null;
}

export interface DocumentRequest {
  type: DocumentType;
  fileName: string;
  contentType: string | null;
  storageReference: string;
}

export interface CustomerDocument {
  id: number;
  customerId: number;
  type: DocumentType;
  fileName: string;
  contentType: string | null;
  storageReference: string;
  status: DocumentStatus;
  reviewNotes: string | null;
  uploadedAt: string;
  reviewedAt: string | null;
  reviewedBy: string | null;
  documentedMonthlyIncome: number | null;
}

export interface LoanProductRequest {
  name: string;
  description: string | null;
  firstLoanMonthlyRatePercent: number;
  subsequentLoanMonthlyRatePercent: number;
  monthlyServiceFee: number;
  creditLifeOffered: boolean;
  minAmount: number;
  maxAmount: number;
  minTermMonths: number;
  maxTermMonths: number;
  stressMarginPercent: number;
  bureauMinScore: number;
  bureauReferScore: number;
  isActive: boolean;
}

export interface LoanProduct extends LoanProductRequest {
  id: number;
  createdAt: string;
}

export interface LoanApplicationRequest {
  customerId: number;
  loanProductId: number;
  requestedAmount: number;
  termMonths: number;
  purpose: string | null;
  incomeType: IncomeType;
  grossMonthlyIncome: number;
  payPeriodIncomes: number[] | null;
  statutoryDeductions: number;
  declaredExpenses: number;
  declaredObligations: number | null;
  householdShared: boolean;
  businessPurpose: boolean;
  businessRevenueEstimate: number | null;
  businessBasis: string | null;
  declaredCourtOrder: boolean | null;
  declaredDebtReview: boolean | null;
  truthConfirmed: boolean;
  replacesLoanId: number | null;
  replacementKind: ReplacementKind | null;
}

export interface LoanApplication {
  id: number;
  applicationNumber: string;
  customerId: number;
  customerName: string;
  loanProductId: number;
  productName: string;
  requestedAmount: number;
  termMonths: number;
  purpose: string | null;
  channel: string;
  status: ApplicationStatus;
  submittedAt: string | null;
  decidedAt: string | null;
  decidedBy: string | null;
  decisionReason: string | null;
  decisionReasonCode: string | null;
  createdAt: string;
  loanId: number | null;
  incomeType: IncomeType;
  grossMonthlyIncome: number;
  payPeriodIncomes: number[] | null;
  statutoryDeductions: number;
  declaredExpenses: number;
  declaredObligations: number | null;
  householdShared: boolean;
  businessPurpose: boolean;
  businessRevenueEstimate: number | null;
  businessBasis: string | null;
  declaredCourtOrder: boolean | null;
  declaredDebtReview: boolean | null;
  truthConfirmed: boolean;
  incomeInconsistent: boolean;
  replacesLoanId: number | null;
  replacementKind: ReplacementKind | null;
}

export interface AssessRequest {
  acceptLowerExpenses: boolean;
  lowerExpensesReason: string | null;
  annexureACompleted: boolean;
  notes: string | null;
}

export interface CalcStep {
  name: string;
  value: number;
  note: string;
}

export interface Assessment {
  id: number;
  loanApplicationId: number;
  assessedAt: string;
  assessedBy: string;
  ruleVersion: string;
  incomeType: IncomeType;
  grossIncomeUsed: number;
  statutoryDeductions: number;
  declaredExpenses: number;
  minimumExpenses: number;
  expensesUsed: number;
  existingObligations: number;
  obligationsSource: string;
  proposedInstalment: number;
  discretionaryIncome: number;
  discretionaryAfterLoan: number;
  stressMarginPercent: number;
  stressedInstalment: number;
  stressedDiscretionaryAfterLoan: number;
  stressPassed: boolean;
  acceptedLowerExpenses: boolean;
  lowerExpensesReason: string | null;
  annexureACompleted: boolean;
  result: AffordabilityResult;
  overIndebtedness: TestResult;
  reasonCodes: string | null;
  messages: string | null;
  latePayments: number;
  maxDaysInArrears: number;
  priorDefaultOrEnforcement: boolean;
  bureauScore: number | null;
  bureauAdverseListing: boolean | null;
  bureauReference: string | null;
  bureauIsSimulated: boolean;
  steps: CalcStep[];
  notes: string | null;
}

export interface RuleOutcome {
  rule: string;
  stage: number;
  result: RuleResult;
  reasonCode: string;
  message: string;
  hardStop: boolean;
}

export interface Decision {
  id: number;
  loanApplicationId: number;
  decidedAt: string;
  decidedBy: string;
  isManual: boolean;
  outcome: DecisionOutcome;
  ruleVersion: string;
  dominantReasonCode: string | null;
  dominantReason: string | null;
  canOfficerOverride: boolean;
  reason: string | null;
  rules: RuleOutcome[];
}

export interface DecisionRequest {
  approved: boolean;
  reason: string;
}

export interface PricingLine {
  number: number;
  dueDate: string;
  principal: number;
  interest: number;
  serviceFee: number;
  insurance: number;
  initiationFee: number;
  vat: number;
  fees: number;
  total: number;
}

export interface Quotation {
  id: number;
  quotationNumber: string;
  loanApplicationId: number;
  status: QuotationStatus;
  presentedAt: string;
  expiresOn: string;
  principal: number;
  termMonths: number;
  sizeCategory: string;
  subSector: string;
  isFirstLoanOfYear: boolean;
  monthlyRatePercent: number;
  annualEquivalentPercent: number;
  initiationFee: number;
  serviceFeePerMonth: number;
  insurance: InsuranceCover;
  insurancePremiumPerMonth: number;
  vatOnFees: number;
  totalInterest: number;
  totalCostOfCredit: number;
  totalRepayable: number;
  firstInstalment: number;
  schedule: PricingLine[];
  language: string;
  registrationNumber: string | null;
  isTest: boolean;
  deliveredAt: string | null;
  deliveryProof: string | null;
  documentText: string;
  documentHash: string;
  templateVersion: string;
  replacedLoanId: number | null;
  settlementValue: number;
  netProceeds: number;
}

export interface QuestionView {
  id: number;
  text: string;
  options: string[];
}

export interface Understanding {
  id: number;
  quotationId: number;
  questions: QuestionView[];
  completed: boolean;
  passed: boolean | null;
  correctCount: number;
  questionCount: number;
  staffCleared: boolean | null;
  reviewNote: string | null;
}

export interface Agreement {
  id: number;
  agreementNumber: string;
  loanApplicationId: number;
  quotationId: number;
  status: AgreementStatus;
  language: string;
  templateVersion: string;
  documentText: string;
  documentHash: string;
  isTest: boolean;
  signatureMethod: string | null;
  signedAt: string | null;
  signedBy: string | null;
  signatureReference: string | null;
  loanId: number | null;
  createdAt: string;
}

export interface SignAgreementRequest {
  method: 'AdvancedElectronic' | 'InPersonSimple';
  location: string | null;
  device: string | null;
}

export interface Loan {
  id: number;
  loanNumber: string;
  loanApplicationId: number;
  customerId: number;
  customerName: string;
  loanProductId: number;
  productName: string;
  principalAmount: number;
  monthlyInterestRatePercent: number;
  annualInterestRate: number;
  termMonths: number;
  initiationFee: number;
  monthlyServiceFee: number;
  insurancePremium: number;
  monthlyInstallment: number;
  disbursementDate: string;
  firstDueDate: string;
  maturityDate: string;
  status: LoanStatus;
  isTest: boolean;
  outstandingPrincipal: number;
  outstandingInterest: number;
  outstandingFees: number;
  totalOutstanding: number;
  arrearsAmount: number;
  daysInArrears: number;
  createdAt: string;
}

export interface ScheduleRow {
  id: number;
  installmentNumber: number;
  dueDate: string;
  principalDue: number;
  interestDue: number;
  feesDue: number;
  totalDue: number;
  principalPaid: number;
  interestPaid: number;
  feesPaid: number;
  totalPaid: number;
  outstanding: number;
  status: InstallmentStatus;
  isOverdue: boolean;
  daysOverdue: number;
  lastPaidDate: string | null;
}

export interface PaymentRequest {
  loanId: number;
  amount: number;
  paymentDate: string | null;
  method: PaymentMethod;
  reference: string | null;
}

export interface PaymentAllocation {
  repaymentScheduleId: number;
  installmentNumber: number;
  feesAmount: number;
  interestAmount: number;
  principalAmount: number;
}

export interface Payment {
  id: number;
  loanId: number;
  amount: number;
  paymentDate: string;
  method: PaymentMethod;
  reference: string | null;
  feesAllocated: number;
  interestAllocated: number;
  principalAllocated: number;
  receivedBy: string | null;
  createdAt: string;
  allocations: PaymentAllocation[] | null;
}

export interface CollectionActivityRequest {
  loanId: number;
  activityType: ActivityType;
  outcome: string | null;
  notes: string | null;
  promisedAmount: number | null;
  promisedDate: string | null;
}

export interface CollectionActivity {
  id: number;
  loanId: number;
  activityType: ActivityType;
  activityDate: string;
  outcome: string | null;
  notes: string | null;
  promisedAmount: number | null;
  promisedDate: string | null;
  promiseStatus: PromiseStatus | null;
  arrearsAmount: number;
  daysInArrears: number;
  createdBy: string | null;
  createdAt: string;
}

export interface AuditLog {
  id: number;
  timestamp: string;
  userId: number | null;
  username: string;
  action: string;
  entityType: string;
  entityId: number | null;
  details: string | null;
  reason: string | null;
  isRead: boolean;
  hash: string;
}

export interface AuditChainResult {
  isValid: boolean;
  checked: number;
  unhashed: number;
  firstBrokenId: number | null;
  message: string;
}

export interface GateResult {
  mode: LendingMode;
  canOriginate: boolean;
  canMoveMoney: boolean;
  isTest: boolean;
  reasons: string[];
}

export interface LendingStatus {
  mode: LendingMode;
  isTest: boolean;
  emergencyStop: boolean;
  registrationStatus: RegistrationStatus;
  registrationNumber: string | null;
}

export interface Registration {
  status: RegistrationStatus;
  registrationNumber: string | null;
  certificateIssueDate: string | null;
  registeredActivities: string | null;
  conditions: string | null;
  sandboxMode: boolean;
  emergencyStop: boolean;
  emergencyStopReason: string | null;
  emergencyStopAt: string | null;
  appliedOverride: boolean;
  appliedOverrideLegalAdvice: string | null;
  appliedOverrideBy: string | null;
  appliedOverrideAt: string | null;
  updatedAt: string;
  updatedBy: string | null;
  gate: GateResult;
}

export interface RegistrationUpdate {
  status: RegistrationStatus;
  registrationNumber: string | null;
  certificateIssueDate: string | null;
  registeredActivities: string | null;
  conditions: string | null;
  reason: string;
}

export interface RegulatoryParameter {
  id: number;
  key: string;
  name: string;
  category: string;
  valueType: ParameterValueType;
  value: string | null;
  unit: string | null;
  legalSource: string;
  verification: VerificationStatus;
  isMandatory: boolean;
  effectiveFrom: string;
  effectiveTo: string | null;
  status: ParameterStatus;
  proposedBy: string;
  proposedAt: string;
  changeReason: string | null;
  reviewedBy: string | null;
  reviewedAt: string | null;
  reviewNote: string | null;
}

export interface ParameterOverview {
  asAt: string;
  parameters: RegulatoryParameter[];
  blockingIssues: string[];
}

export interface ParameterProposal {
  key: string;
  value: string;
  effectiveFrom: string;
  verification: VerificationStatus;
  legalSource: string | null;
  changeReason: string;
}

export interface Obligation {
  id: number;
  name: string;
  legalSource: string;
  frequency: ObligationFrequency;
  dueDateRule: string;
  nextDueDate: string | null;
  owner: string | null;
  status: ObligationStatus;
  reminderDaysBefore: number;
  evidenceReference: string | null;
  notes: string | null;
  lastSubmittedOn: string | null;
  isOverdue: boolean;
  reminderDue: boolean;
  daysUntilDue: number | null;
  updatedAt: string;
  updatedBy: string | null;
}

export type ObligationRequest = Omit<
  Obligation,
  'id' | 'isOverdue' | 'reminderDue' | 'daysUntilDue' | 'updatedAt' | 'updatedBy'
>;

export interface Holiday {
  id: number | null;
  date: string;
  name: string;
  isAdHoc: boolean;
}

export interface BusinessDayAdd {
  from: string;
  days: number;
  result: string;
}

export interface BusinessDayCount {
  from: string;
  to: string;
  businessDays: number;
}

export interface StaffUser {
  id: number;
  username: string;
  role: Role;
  customerId: number | null;
  createdAt: string;
}

// ---- Governance, templates, reasons and delivery ----

export type ModelStatus = 'Draft' | 'Approved' | 'Retired';
export type ModelRole = 'Champion' | 'Challenger';
export type TemplateType = 'Quotation' | 'Agreement' | 'ReasonLetter';
export const TEMPLATE_TYPES: TemplateType[] = ['Quotation', 'Agreement', 'ReasonLetter'];
export type TemplateStatus = 'Draft' | 'Approved' | 'Retired';
export type ReasonRequestStatus = 'Open' | 'LetterReady' | 'Delivered';
export type ReplacementKind = 'TopUp' | 'Increase' | 'Refinance' | 'Consolidation';
export const REPLACEMENT_KINDS: ReplacementKind[] = ['TopUp', 'Increase', 'Refinance', 'Consolidation'];

export interface ModelVariable {
  name: string;
  weight: number;
}

export interface ScoringModel {
  id: number;
  name: string;
  version: number;
  label: string;
  status: ModelStatus;
  role: ModelRole;
  variables: ModelVariable[];
  baseScore: number;
  cutOff: number;
  notes: string | null;
  testResultsJson: string;
  author: string;
  createdAt: string;
  approver: string | null;
  approvedAt: string | null;
  effectiveFrom: string | null;
}

export interface ModelRequest {
  name: string;
  variables: ModelVariable[];
  baseScore: number;
  cutOff: number;
  notes: string | null;
}

export interface ModelCheck {
  isAcceptable: boolean;
  prohibited: string[];
  proxies: string[];
  unknown: string[];
  duplicates: string[];
}

export interface Feature {
  name: string;
  description: string;
}

export interface ProhibitedInfo {
  grounds: string[];
  proxies: { variable: string; reason: string }[];
  note: string;
}

export interface GroupStat {
  dimension: string;
  group: string;
  applications: number;
  approved: number;
  declined: number;
  referred: number;
  approvalRatePercent: number;
  averageMonthlyRate: number;
  topDeclineReason: string | null;
  materialDisparity: boolean;
}

export interface ChallengerSummary {
  modelId: number;
  model: string;
  applications: number;
  wouldApprove: number;
  liveApproved: number;
  disagreements: number;
  averageScore: number;
}

export interface Monitoring {
  from: string;
  to: string;
  decisions: number;
  groups: GroupStat[];
  challengers: ChallengerSummary[];
  method: string;
}

export interface ClauseHit {
  ruleId: string;
  description: string;
  match: string;
}

export interface DocumentTemplate {
  id: number;
  type: TemplateType;
  language: string;
  version: number;
  name: string;
  body: string;
  status: TemplateStatus;
  effectiveFrom: string | null;
  clauseHits: ClauseHit[];
  createdBy: string;
  createdAt: string;
  reviewedBy: string | null;
  reviewedAt: string | null;
  reviewNote: string | null;
  reviewDue: string | null;
  reviewOverdue: boolean;
}

export interface TemplateFieldInfo {
  type: TemplateType;
  required: string[];
  optional: string[];
}

export interface TemplateFieldsResponse {
  types: TemplateFieldInfo[];
  plainLanguageChecklist: string[];
  syntax: string;
}

export interface ReasonRequest {
  id: number;
  loanApplicationId: number;
  applicationNumber: string;
  customerName: string;
  requestedAt: string;
  requestedVia: string;
  dueOn: string;
  status: ReasonRequestStatus;
  dominantReasonCode: string | null;
  plainReason: string | null;
  letterText: string | null;
  letterAt: string | null;
  deliveredAt: string | null;
  deliveredVia: DeliveryChannel | null;
  deliveryProof: string | null;
  handledBy: string | null;
  overdue: boolean;
  dueSoon: boolean;
  daysTaken: number | null;
}

export interface ReasonReport {
  total: number;
  delivered: number;
  open: number;
  overdue: number;
  averageDaysTaken: number | null;
  maxDaysTaken: number | null;
}

export interface DeliveryRecord {
  id: number;
  customerId: number;
  loanApplicationId: number | null;
  documentType: string;
  documentId: number;
  documentHash: string;
  channel: DeliveryChannel;
  sentAt: string;
  proof: string;
  sentBy: string;
  isReplacementCopy: boolean;
}

export type AddressSource = 'Agreement' | 'WrittenRequest' | 'Email';

export interface NoticeAddress {
  id: number;
  customerId: number;
  address: string;
  source: AddressSource;
  recordedAt: string;
  recordedBy: string;
}

export interface Settlement {
  loanId: number;
  loanNumber: string;
  value: number;
  principal: number;
  interestAndFeesDue: number;
  unearnedWaived: number;
}
