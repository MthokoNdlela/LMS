using LoanManagement.Api.Models;

namespace LoanManagement.Api.Data;

// The first versions of the public pages. They are drafts: a person other than the author approves them before they
// are published (in test mode they are shown as drafts so the site can be seen). Every figure is a merge field.
public static class WebsiteSeed
{
    public record SeedPage(string Slug, SitePageKind Kind, int Order, string Title, string Body);

    public static IEnumerable<SeedPage> Pages()
    {
        yield return new("home", SitePageKind.Marketing, 1, "Short term loans with a full affordability check",
            """
            We offer short term loans of up to {{MaxAmount}}. You pay them back over up to {{MaxTerm}} months.

            ## Before you apply
            We check what you can afford before we offer you a loan. This protects you from taking on debt that you cannot pay back.

            ## What it costs
            Our interest rate is {{FirstLoanRate}}% a month on your first loan of the year. The monthly service fee is {{ServiceFee}}. You will see every cost in rand before you agree to anything.

            ## Your choices
            - You decide whether to apply.
            - You can ask us to explain anything in plain words.
            - You can pay your loan off early at any time.

            Our registration details are at the bottom of every page.
            """);

        yield return new("how-it-works", SitePageKind.Marketing, 2, "How it works",
            """
            Getting a loan with us has six steps.

            ## 1. Create an account
            You give us your name, identity number, cell phone number and email address. We send you a code to check each one.

            ## 2. Tell us about your money
            You tell us what you earn and what you spend. You upload proof of your income.

            ## 3. We check what you can afford
            We look at your credit record and at your income and spending. We only offer a loan that you can afford.

            ## 4. You get a quotation
            If we can offer you a loan, we send you a quotation. It shows every cost. The price stays the same for five business days.

            ## 5. You read and sign
            You read the whole agreement. You sign it on your phone or computer. You get a free copy.

            ## 6. You get your money and pay it back
            We pay the money into your own bank account. You pay back in instalments, or sooner if you like.
            """);

        yield return new("costs-and-fees", SitePageKind.Marketing, 3, "What a loan costs",
            """
            We show the cost of a loan in rand and as a rate for each month.

            ## What you pay
            - Interest: {{FirstLoanRate}}% a month on your first loan of the year, and {{SubsequentLoanRate}}% a month after that.
            - Service fee: {{ServiceFee}} a month.
            - Initiation fee: paid once. The law sets the most we may charge, and your quotation shows the exact amount.
            - Credit life insurance: only if you choose it. You can say no.

            ## How much you can borrow
            You can borrow from {{MinAmount}} to {{MaxAmount}}, for up to {{MaxTerm}} months.

            ## See your own example
            Use the calculator below. It uses our live prices, so it always shows what we may charge today.

            We never charge you a fee for paying early. We never add a charge when you pay us.
            """);

        yield return new("faq", SitePageKind.Marketing, 4, "Questions people ask",
            """
            ## Do you check my credit record?
            Yes. We look at your credit record and at what you can afford before we offer a loan.

            ## Will I be approved?
            We cannot say before we have checked. If we cannot offer you a loan, we will tell you why. You can ask for the reason in writing.

            ## Can I pay my loan off early?
            Yes. You can pay any amount at any time. You will never pay a penalty for paying early.

            ## What if I cannot pay on time?
            Please contact us early. We would rather help you find a way than let the account fall behind.

            ## Can I change my mind?
            You can withdraw your application at any time before you sign.

            ## Do you ask for my bank card or PIN?
            Never. We will never ask for your PIN, your password or your bank card.
            """);

        yield return new("contact-and-complaints", SitePageKind.CompanyInfo, 5, "Contact us and complaints",
            """
            ## Who we are
            {{CompanyName}}. Our registered address is {{RegisteredAddress}}. Our registration number is {{RegistrationNumber}}.

            ## How to reach us
            - Email: {{ContactEmail}}
            - Phone: {{ContactPhone}}

            ## If you are not happy
            Write to us and tell us what went wrong. We will answer you in writing within the time set in our complaints policy.

            If we cannot solve the problem, you can take it to the National Credit Regulator or to the credit ombud.
            """);

        yield return new("terms", SitePageKind.Legal, 6, "Terms of use",
            """
            ## Using this website
            This website gives you information about our loans and lets you apply for one. By using it, you agree to these terms.

            ## What the website is
            The information on this website is not an offer. A loan only exists after we have assessed your application, you have received a quotation, and you have signed the agreement.

            ## Your account
            Keep your password private. Do not share the codes we send you. We will never ask you for your PIN or online banking password.

            ## Accurate information
            You must give us true and complete information. If you give us false information, we may refuse your application.

            ## Changes
            We may change these terms. The terms shown on the website are the ones that apply when you use it.
            """);

        yield return new("privacy", SitePageKind.Legal, 7, "Privacy notice",
            """
            ## What we collect
            We collect your name, identity number, contact details, income, spending, credit record and bank details. We collect them to assess your application and to manage your loan.

            ## Why we use it
            We use your information only for the purposes the National Credit Act and other laws allow or require. We do not use it for marketing unless you have agreed.

            ## Who we share it with
            We share it with credit bureaux, the National Credit Regulator, and others the law requires. We keep a record of every time we share your information.

            ## Your rights
            You can ask to see the information we hold about you. You can ask us to correct it. You can choose not to receive marketing from us.

            ## Cookies
            We use necessary cookies to keep you signed in. We use other cookies only if you agree.

            ## Complaints
            If you think we have misused your information, contact us. You can also complain to the Information Regulator.
            """);
    }
}
