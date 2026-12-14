// Stable error codes sent by CourseChatHub (CourseChatHubErrors in C#): the page shows its own localized text
// instead of the hub's English sentence, and knows which ones are permanent.
export const HubErrors = Object.freeze({
    notEnrolled: "not-enrolled",       // permanent: stop retrying
    slowDown: "slow-down",             // one message every two seconds
    messageLength: "message-length",   // 1 to 1000 characters
});

/** Why the server refused this account for good, or null when retrying may still work. */
export const Refusals = Object.freeze({
    notEnrolled: HubErrors.notEnrolled,     // enrolment removed or refunded
    staffTwoFactor: "staff-2fa-required",   // StaffTwoFactorHubFilter.RequiredCode
    forbidden: "forbidden",                 // 403 at negotiate (staff account without two-factor)
});

export const refusalCode = (error) => {
    const message = String(error?.message ?? "");
    if (message.includes(Refusals.notEnrolled)) return Refusals.notEnrolled;
    if (message.includes(Refusals.staffTwoFactor)) return Refusals.staffTwoFactor;
    if (error?.statusCode === 403 || /Status code '403'/.test(message)) return Refusals.forbidden;
    return null;
};

/** The code inside a HubException message ("... HubException: slow-down"), or null. */
export const hubErrorCode = (error) => {
    const message = String(error?.message ?? "");
    return Object.values(HubErrors).find((code) => message.includes(code)) ?? null;
};
