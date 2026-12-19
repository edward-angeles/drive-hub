import { auth, createUserWithEmailAndPassword, updateProfile } from "./firebase.js";
import { bindRoleToggle, postSession, selectedRole, showMessage } from "./session.js";

const registerForm = document.getElementById("registerForm");
const messageDiv = document.getElementById("messageDiv");

bindRoleToggle();

registerForm.addEventListener("submit", async (e) => {
    e.preventDefault();

    const fullName = document.getElementById("fullName").value.trim();
    const email = document.getElementById("email").value;
    const password = document.getElementById("password").value;
    const confirmPassword = document.getElementById("confirmPassword").value;
    const role = selectedRole();

    try {
        if (password !== confirmPassword) {
            throw new Error("Passwords do not match");
        }

        if (role !== "Buyer" && role !== "Seller") {
            throw new Error("Choose Buyer or Seller.");
        }

        const credential = await createUserWithEmailAndPassword(auth, email, password);

        if (fullName) {
            await updateProfile(credential.user, { displayName: fullName });
        }

        const idToken = await credential.user.getIdToken(true);
        const session = await postSession(idToken, { role, fullName, returnUrl: registerForm.dataset.returnUrl });

        showMessage(messageDiv, "Registration successful!");
        window.location.href = session.redirectUrl || "/Parts";
    } catch (error) {
        console.error("Registration failed:", error);
        showMessage(messageDiv, error.message || "Registration failed. Please try again.");
    }
});
