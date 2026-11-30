import { auth, signInWithEmailAndPassword } from "./firebase.js";
import { postSession } from "./session.js";

const loginForm = document.getElementById("loginForm");
const messageDiv = document.getElementById("messageDiv");

loginForm.addEventListener("submit", async (e) => {
    e.preventDefault();

    const email = document.getElementById("email").value;
    const password = document.getElementById("password").value;

    try {
        const credential = await signInWithEmailAndPassword(auth, email, password);
        const idToken = await credential.user.getIdToken();
        const session = await postSession(idToken);


//Is my program hitting this point?
        alert("Login successful!");
        window.location.href = session.redirectUrl || "/Parts";
    } catch (error) {
        console.error("Login failed:", error);
        showMessage(error.message || "Login failed. Please try again.");
    }
});

function showMessage(message) {
    messageDiv.textContent = message;
}
