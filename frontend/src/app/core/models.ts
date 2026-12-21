export type ApplicationStatus = 'Draft' | 'Submitted' | 'UnderReview' | 'Approved' | 'Declined' | 'Withdrawn';
export type LoanStatus =
  | 'Active' | 'Settled' | 'Defaulted' | 'WrittenOff' | 'InArrears' | 'DefaultNoticeSent' | 'UnderDebtReview' | 'Restructured'
  | 'SuspendedByCourt' | 'InEnforcement' | 'Terminated' | 'Closed';
export type DocumentType = 'IdDocument' | 'ProofOfAddress' | 'ProofOfIncome' | 'Payslip' | 'BankStatement' | 'FinancialStatement' | 'Other' | 'SignedAgreement';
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
  hasContent?: boolean;
  sizeBytes?: number;
  contentHash?: string | null;
  scannedAt?: string | null;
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
  signingPlace?: SigningPlace | null;
  signingLocation?: string | null;
  originationChannel?: string | null;
  signingExceptionReason?: string | null;
}

export type SigningPlace = 'Remote' | 'Branch' | 'PrivateDwelling' | 'Workplace';

export interface SignAgreementRequest {
  method: 'AdvancedElectronic' | 'InPersonSimple';
  location: string | null;
  device: string | null;
  place?: SigningPlace | null;
  privateDwellingException?: string | null;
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
  accessExpiresAt: string | null;
  accessReason: string | null;
  accessEnded: boolean;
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

// ---- Modules 6 to 9 ----

export interface LedgerEntryView {
  id: number; type: string; component: string; direction: string; amountCents: number; valueDate: string;
  postingDate: string; reference: string; reversesEntryId: number | null; hash: string;
}
export interface LedgerView { balanceCents: number; firstBrokenEntry: number | null; entries: LedgerEntryView[] }
export interface StatementSummary {
  id: number; statementNumber: string; periodStart: string; periodEnd: string; openingCents: number; closingCents: number;
  arrearsAmount: number; isDuplicate: boolean; deliveredAt: string | null; deliveredVia: string | null;
}
export interface StatementDetail extends StatementSummary { text: string; hash: string }
export interface BalanceRequestView {
  id: number; requestedAt: string; channel: string; dueOn: string; status: string; oral: boolean; text: string | null; note: string | null;
}
export interface SettlementQuoteView {
  id: number; quoteNumber: string; settlementDate: string; dueBy: string; totalCents: number; principalCents: number;
  interestCents: number; feesCents: number; status: string; deliveredAt: string | null; validUntil: string | null; text: string;
}
export interface DisputeView {
  id: number; disputeNumber: string; loanId: number; receivedOn: string; reasons: string; disputedAmount: number; status: string;
  responseDue: string; answeredAt: string | null; responseText: string | null; outcome: string | null; referenceNumber: string | null;
}
export interface AuthorisationView {
  id: number; bankName: string; accountHolder: string; accountMasked: string; maxAmount: number; formulaIsAmountDue: boolean;
  permittedDays: string; reducedToWritingOn: string | null; form27SentAt: string | null; status: string;
}
export interface ChangeView {
  id: number; kind: string; subject: string; description: string; oldValue: number | null; newValue: number | null; status: string;
  blockedReason: string | null; earliestEffective: string | null; effectiveOn: string | null; amendedAgreementDueBy: string | null;
}
export interface TermVersionView { version: number; effectiveFrom: string; source: string; monthlyRatePercent: number; monthlyServiceFee: number; termMonths: number }
export interface DefaultNoticeView {
  id: number; createdAt: string; method: string; address: string; trackingReference: string | null; postalConfirmation: string | null;
  recipientName: string | null; recipientMark: string | null; deliveredOn: string | null; response: string; text: string;
}
export interface EligibilityView { eligible: boolean; reasons: string[]; businessDaysInDefault: number; businessDaysSinceNotice: number | null }
export interface StateChangeView { id: number; from: string; to: string; actor: string; reason: string | null; at: string }
export interface PrescriptionInfo {
  view: { debtDue: string | null; date: string | null; status: string; years: number };
  events: { id: number; type: string; date: string; note: string | null }[];
}
export interface EpisodeView {
  id: number; loanId: number; startDate: string; arrearsAmount: number; businessDaysInDefault: number; calendarDaysInDefault: number;
  bucket: string; underRearrangement: boolean; closedOn: string | null;
}
export interface AgingRow { bucket: string; count: number; arrears: number }
export interface AdverseActionView {
  id: number; loanId: number; action: string; description: string; status: string; requestedBy: string; requestedAt: string;
  independentReason: string | null; decidedBy: string | null;
}
export interface StaffTaskView { id: number; kind: string; loanId: number | null; title: string; details: string | null; amount: number | null; dueOn: string; done: boolean }
export interface LegalOrderView {
  id: number; loanId: number; type: string; orderDate: string; effectiveFrom: string; effectiveTo: string | null; copyReference: string;
  status: string; recordedBy: string; approvedBy: string | null;
}
export interface DebtReviewView {
  id: number; customerId: number; applicationDate: string; counsellorName: string; status: string; outcome: string;
  terminationDecisionDue: string; terminationNoticeOn: string | null;
}
export interface MetricView { key: string; label: string; value: number; definition: string }
export interface DashboardView { metrics: MetricView[]; aging: Record<string, number> }
export interface ExceptionView {
  id: number; testId: string; loanId: number | null; severity: string; ncaSection: string; description: string; recommendedAction: string;
  owner: string; status: string; detectedOn: string; dueOn: string; escalated: boolean; resolvedOn: string | null;
}
export interface ComplianceRunView { id: number; runAt: string; runBy: string; testsRun: number; findings: number; critical: number; high: number; medium: number; low: number; openExceptions: number }
export interface ComplianceTestView { id: string; name: string; section: string }
export interface ComplaintView {
  id: number; reference: string; customerId: number; category: string; description: string; receivedOn: string; responseDue: string;
  status: string; route: string; routeReference: string | null; escalated: boolean; outcome: string | null; rootCause: string | null;
}
export interface CommunicationView { id: number; kind: string; title: string; body: string; channel: string; status: string; author: string; approvedBy: string | null }
export interface BureauEventView { id: number; loanId: number; type: string; occurredOn: string; status: string; mustBeSentBy: string | null; heldUntil: string | null; heldReason: string | null; reference: string | null }
export interface BureauChallengeView { id: number; loanId: number; description: string; raisedOn: string; outcome: string; doNotReport: boolean }
export interface LegalHoldView { id: number; customerId: number | null; loanId: number | null; reason: string; placedBy: string; placedAt: string; releasedAt: string | null }
export interface DeletionView { id: number; customerId: number; reason: string; retentionEndsOn: string; status: string; requestedBy: string; certificateHash: string | null }

// ---- Inspection, exports and marketing choices (8.1, 9.2, 9.7) ----
export interface OptOutRow { customerId: number; customer: string; telemarketing: boolean; listSharing: boolean; massMessages: boolean; limitIncreases: boolean; chosenAt: string; channel: string; textVersion: string }
export interface MarketingBreachView { kind: string; recordId: number; customerId: number; at: string; detail: string }
export interface OptOutReportView {
  customersWithChoices: number; telemarketing: number; listSharing: number; massMessages: number; limitIncreases: number; blockedSends: number;
  optOuts: OptOutRow[]; breaches: MarketingBreachView[];
}
export interface ExportRecordView { id: number; kind: string; purpose: string; scope: string; rowCount: number; contentHash: string; exportedBy: string; at: string }
export interface IntegrityView { checkedAt: string; ok: boolean; failures: { record: string; id: number; detail: string }[] }
export interface CertificateView { id: number; registrationNumber: string; fileName: string; contentType: string; sizeBytes: number; contentHash: string; uploadedBy: string; uploadedAt: string }
export interface PremisesItem {
  premises: { id: number; name: string; address: string; isActive: boolean; displayConfirmedOn: string | null; displayConfirmedBy: string | null };
  reminderDue: boolean; reminder: string | null;
}

// ---- Module 10.1: the public website ----
export type SitePageKind = 'Marketing' | 'Legal' | 'CompanyInfo';
export interface PublicPageLink { slug: string; title: string; kind: SitePageKind }
export interface PublicSite {
  companyName: string; registeredAddress: string; email: string; phone: string; registrationStatus: string; registrationNumber: string | null;
  isRegistered: boolean; holding: boolean; isTest: boolean; holdingMessage: string | null; pages: PublicPageLink[]; maxAmount: number; maxTermMonths: number;
}
export interface PublicPage { slug: string; title: string; kind: SitePageKind; body: string; version: number; publishedAt: string | null; isPreview: boolean }
export interface CostInstalment { number: number; dueDate: string; amount: number }
export interface CostExample {
  amount: number; termMonths: number; monthlyRatePercent: number; annualEquivalentPercent: number; initiationFee: number; serviceFeePerMonth: number;
  vatOnFees: number; totalInterest: number; totalCostOfCredit: number; totalRepayable: number; firstInstalment: number;
  instalments: CostInstalment[]; ruleVersion: string; note: string; calculatedOn: string; isTest: boolean;
}
export interface ContentIssue { code: string; message: string }
export interface SitePageVersionView {
  version: {
    id: number; sitePageId: number; version: number; title: string; body: string; contentHash: string; status: string; readingGrade: number;
    author: string; createdAt: string; reviewedBy: string | null; reviewNote: string | null; publishedAt: string | null;
  };
  issues: ContentIssue[];
}
export interface SitePageAdminView {
  page: { id: number; slug: string; kind: SitePageKind; sortOrder: number; isActive: boolean };
  title: string | null;
  published: { version: number; publishedAt: string | null } | null;
  latest: { id: number; version: number; status: string } | null;
  versions: number;
}

// ---- Module 10.2: the consumer's own account ----
export type PreferenceKindName = 'Language' | 'DocumentDelivery' | 'NoticeAddress' | 'NoticeEmail' | 'Section129Delivery';
export interface ConsumerWording { kind: PreferenceKindName; text: string; version: string; needsStepUp: boolean }
export interface ConsumerPreferenceView { kind: PreferenceKindName; value: string; detail: string | null; wordingVersion: string; recordedAt: string }
export interface ConsumerProfile {
  customerId: number; firstName: string; lastName: string; maskedId: string; email: string; mobile: string; emailVerified: boolean; mobileVerified: boolean;
  identityVerified: boolean; language: string; documentDelivery: string; noticeAddress: string | null; noticeEmail: string | null; section129: string;
  section129Location: string | null; preferencesComplete: boolean; missing: string[]; history: ConsumerPreferenceView[]; uiLanguage?: string;
}
export interface ConsumerRegisterBody {
  firstName: string; lastName: string; idNumber: string; mobile: string; email: string; password: string; language: string; privacyAccepted: boolean;
  website?: string; secondsOnForm?: number;
}
export interface ConsumerRegisterResponse extends AuthResponse { mobileTestCode: string | null; emailTestCode: string | null }
export interface CodeSent { expiresAt: string; sentTo: string; testCode: string | null }

// ---- 10.13 to 10.15: flags, the support console and channels ----
export type FlagStatusName = 'Open' | 'Cleared' | 'Confirmed';
export interface FlagQueueItem {
  kind: 'Fraud' | 'Document'; id: number; customerId: number; customer: string; applicationId: number | null; applicationNumber: string | null; code: string;
  detail: string; status: FlagStatusName; createdAt: string; correctionNote: string | null; reviewNote: string | null; reviewedBy: string | null;
}
export interface MyCheck { id: number; message: string; status: string; correctionNote: string | null; correctionAt: string | null; createdAt: string }
export interface SupportSearchRow { customerId: number; name: string; idNumber: string; email: string; mobile: string | null; hasAccount: boolean }
export interface SupportAccount {
  email: string; emailVerified: boolean; mobile: string | null; mobileVerified: boolean; locked: boolean; lockedUntil: string | null; failedSignIns: number;
  lastSignInAt: string | null; uiLanguage: string; documentLanguage: string; identityVerified: boolean; identityMethod: string | null;
}
export interface SupportOverview {
  customerId: number; name: string; idNumber: string; account: SupportAccount;
  applications: { id: number; number: string; status: string; stage: string; lastStep: number; stepName: string | null; lastSavedAt: string | null; submittedAt: string | null; channel: string; openFlags: number }[];
  documents: { id: number; type: string; fileName: string; status: string; uploadedAt: string; openFlags: number }[];
  loans: { id: number; number: string; status: string; principal: number }[];
  bank: { bank: string; account: string; status: string; verifiedAt: string | null; failureReason: string | null; payout: string | null } | null;
  messages: { kind: string; channel: string; status: string; createdAt: string; sentAt: string | null; deliveredAt: string | null; readAt: string | null }[];
  requests: { kind: string; id: number; reference: string; title: string; status: string; requestedAt: string; dueOn: string | null; overdue: boolean }[];
  flags: { kind: string; id: number; code: string; detail: string; status: string; createdAt: string; hasCorrection: boolean }[];
  notes: { id: number; text: string; author: string; createdAt: string }[];
}
export interface StuckItem { kind: 'Unverified' | 'DraftIdle' | 'ReferralLate'; customerId: number; customer: string; detail: string; since: string; applicationNumber: string | null }
