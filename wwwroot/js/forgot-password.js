import { auth, sendPasswordResetEmail } from "./firebase.js";

const form = document.getElementById("forgotPasswordForm");
const messageDiv = document.getElementById("messageDiv");
const button = form.querySelector("button");

form.addEventListener("submit", async (event) => {
    event.preventDefault();

    const email = document.getElementById("email").value.trim();
    const token = form.querySelector('input[name="__RequestVerificationToken"]')?.value ?? "";

    button.disabled = true;
    showMessage("", "");

    try {
        const response = await fetch("/Account/ForgotPassword", {
            method: "POST",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded",
                RequestVerificationToken: token
            },
            body: new URLSearchParams({
                email,
                __RequestVerificationToken: token
            })
        });

        const payload = await response.json().catch(() => ({}));
        if (!response.ok) {
            showMessage(payload.error || "Unable to look up that email.", "error");
            return;
        }

        await sendPasswordResetEmail(auth, email, {
            url: `${window.location.origin}/Account/Login`,
            handleCodeInApp: false
        });

        form.reset();
        showMessage("Check your email. Use the link to choose a new password, then sign in again.", "success");
    } catch (error) {
        console.error("Password reset failed:", error);
        const message = error?.code === "auth/too-many-requests"
            ? "Too many attempts. Wait a few minutes and try again."
            : "Unable to send the reset email. Try again.";
        showMessage(message, "error");
    } finally {
        button.disabled = false;
    }
});

function showMessage(message, kind) {
    messageDiv.textContent = message;
    messageDiv.style.color = kind === "success" ? "#176b57" : "#dc2626";
}
