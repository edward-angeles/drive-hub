import { auth, signInWithEmailAndPassword } from "./firebase.js";
import { postSession, showMessage } from "./session.js";

const loginForm = document.getElementById("loginForm");
const messageDiv = document.getElementById("messageDiv");

loginForm.addEventListener("submit", async (e) => {
    e.preventDefault();

    const email = document.getElementById("email").value;
    const password = document.getElementById("password").value;

    try {
        const credential = await signInWithEmailAndPassword(auth, email, password);
        const idToken = await credential.user.getIdToken();
        const session = await postSession(idToken, { returnUrl: loginForm.dataset.returnUrl });

        alert("Login successful!");
        window.location.href = session.redirectUrl || "/Parts";
    } catch (error) {
        console.error("Login failed:", error);
        showMessage(messageDiv, error.message || "Login failed. Please try again.");
    }
});
