import { Routes } from '@angular/router';
import { adminGuard, applicantGuard, authGuard, roleGuard, staffFormGuard } from './core/auth.http';
import { Shell } from './layout/shell';

export const routes: Routes = [
  // The public website: no sign-in needed.
  {
    path: 'site',
    loadComponent: () => import('./pages/site/site-layout').then((m) => m.SiteLayout),
    children: [
      // The front page has no :slug in its URL, so the slug is supplied as route data (bound to the page's slug input).
      { path: '', pathMatch: 'full', data: { slug: 'home' }, loadComponent: () => import('./pages/site/site-page').then((m) => m.SitePageView) },
      { path: 'register', loadComponent: () => import('./pages/consumer/register').then((m) => m.ConsumerRegister) },
      { path: 'recover', loadComponent: () => import('./pages/consumer/recover').then((m) => m.ConsumerRecover) },
      { path: ':slug', loadComponent: () => import('./pages/site/site-page').then((m) => m.SitePageView) },
    ],
  },
  { path: 'login', loadComponent: () => import('./pages/login/login').then((m) => m.Login) },
  {
    path: '',
    component: Shell,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      // Staff only (the API enforces this too).
      { path: 'dashboard', canActivate: [adminGuard], loadComponent: () => import('./pages/dashboard/dashboard').then((m) => m.Dashboard) },
      { path: 'customers', canActivate: [adminGuard], loadComponent: () => import('./pages/customers/customer-list').then((m) => m.CustomerList) },
      { path: 'products', canActivate: [adminGuard], loadComponent: () => import('./pages/products/product-list').then((m) => m.ProductList) },
      { path: 'audit', canActivate: [roleGuard('Administrator', 'ComplianceOfficer', 'Auditor')], loadComponent: () => import('./pages/audit/audit-log').then((m) => m.AuditLogPage) },
      { path: 'compliance/registration', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/registration').then((m) => m.RegistrationPage) },
      { path: 'compliance/parameters', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/parameters').then((m) => m.ParametersPage) },
      { path: 'compliance/calendar', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/calendar').then((m) => m.CalendarPage) },
      { path: 'compliance/templates', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/templates').then((m) => m.TemplatesPage) },
      { path: 'compliance/website', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/website').then((m) => m.WebsiteAdmin) },
      { path: 'compliance/models', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/models').then((m) => m.ModelsPage) },
      { path: 'reasons', canActivate: [adminGuard], loadComponent: () => import('./pages/compliance/reasons').then((m) => m.ReasonsPage) },
      { path: 'collections', canActivate: [adminGuard], loadComponent: () => import('./pages/oversight/work-queues').then((m) => m.WorkQueues) },
      { path: 'compliance/console', canActivate: [roleGuard('Administrator', 'ComplianceOfficer', 'Auditor')], loadComponent: () => import('./pages/oversight/compliance-console').then((m) => m.ComplianceConsole) },
      { path: 'admin/users', canActivate: [roleGuard('Administrator')], loadComponent: () => import('./pages/admin/users').then((m) => m.UsersPage) },
      // The support console and the fraud flag queue (staff who help customers; the API checks the role again).
      { path: 'support', canActivate: [roleGuard('Administrator', 'ComplianceOfficer', 'CreditOfficer', 'CollectionsAgent', 'Finance')], loadComponent: () => import('./pages/support/support-console').then((m) => m.SupportConsole) },
      { path: 'fraud', canActivate: [roleGuard('Administrator', 'ComplianceOfficer', 'CreditOfficer', 'CollectionsAgent', 'Finance')], loadComponent: () => import('./pages/support/flag-queue').then((m) => m.FlagQueue) },
      // Applicants land on their account dashboard.
      { path: 'home', pathMatch: 'full', redirectTo: 'account' },
      { path: 'account', pathMatch: 'full', loadComponent: () => import('./pages/dashboard/applicant-home').then((m) => m.ApplicantHome) },
      { path: 'account/inbox', canActivate: [applicantGuard], loadComponent: () => import('./pages/portal/inbox').then((m) => m.Inbox) },
      { path: 'account/information', canActivate: [applicantGuard], loadComponent: () => import('./pages/portal/my-information').then((m) => m.MyInformation) },
      { path: 'account/verify', loadComponent: () => import('./pages/consumer/verify').then((m) => m.ConsumerVerify) },
      { path: 'account/preferences', loadComponent: () => import('./pages/consumer/preferences').then((m) => m.ConsumerPreferences) },
      // Shared: Admins see everything, Applicants only their own records (the API scopes the data).
      { path: 'customers/new', loadComponent: () => import('./pages/customers/customer-form').then((m) => m.CustomerForm) },
      { path: 'customers/:id', loadComponent: () => import('./pages/customers/customer-detail').then((m) => m.CustomerDetail) },
      { path: 'customers/:id/edit', loadComponent: () => import('./pages/customers/customer-form').then((m) => m.CustomerForm) },
      { path: 'applications', loadComponent: () => import('./pages/applications/application-list').then((m) => m.ApplicationList) },
      // The online application, quotation and signing (applicants). Staff keep the staff form and the detail page.
      { path: 'apply', canActivate: [applicantGuard], loadComponent: () => import('./pages/journey/apply').then((m) => m.Apply) },
      { path: 'applications/new', canActivate: [staffFormGuard], loadComponent: () => import('./pages/applications/application-form').then((m) => m.ApplicationForm) },
      { path: 'applications/:id/offer', canActivate: [applicantGuard], loadComponent: () => import('./pages/journey/offer-flow').then((m) => m.OfferFlow) },
      { path: 'applications/:id/sign', canActivate: [applicantGuard], loadComponent: () => import('./pages/journey/sign-flow').then((m) => m.SignFlow) },
      { path: 'applications/:id', loadComponent: () => import('./pages/journey/application-status').then((m) => m.ApplicationEntry) },
      { path: 'applications/:id/edit', canActivate: [staffFormGuard], loadComponent: () => import('./pages/applications/application-form').then((m) => m.ApplicationForm) },
      { path: 'loans', loadComponent: () => import('./pages/loans/loan-list').then((m) => m.LoanList) },
      // Payout, debit order and online payments for the consumer's own loans (the API scopes the data).
      { path: 'account/bank', canActivate: [applicantGuard], loadComponent: () => import('./pages/banking/bank-details').then((m) => m.BankDetails) },
      { path: 'loans/:id/payout', canActivate: [applicantGuard], loadComponent: () => import('./pages/banking/payout-status').then((m) => m.PayoutStatus) },
      { path: 'loans/:id/debit-order', canActivate: [applicantGuard], loadComponent: () => import('./pages/banking/debit-order').then((m) => m.DebitOrder) },
      { path: 'loans/:id/pay', canActivate: [applicantGuard], loadComponent: () => import('./pages/loans/pay').then((m) => m.Pay) },
      { path: 'loans/:id/settle', canActivate: [applicantGuard], loadComponent: () => import('./pages/loans/settle').then((m) => m.Settle) },
      { path: 'payouts', canActivate: [adminGuard], loadComponent: () => import('./pages/payouts/payouts').then((m) => m.Payouts) },
      { path: 'loans/:id/servicing', loadComponent: () => import('./pages/servicing/loan-servicing').then((m) => m.LoanServicing) },
      { path: 'loans/:id', loadComponent: () => import('./pages/loans/loan-detail').then((m) => m.LoanDetail) },
    ],
  },
  { path: '**', redirectTo: '' },
];
