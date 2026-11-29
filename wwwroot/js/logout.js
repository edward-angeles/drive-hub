import { auth, signOut } from "./firebase.js";

const logoutForm = document.getElementById("logoutForm");

logoutForm?.addEventListener("submit", async (e) => {
    e.preventDefault();

    const confirmed = confirm("Are you sure you want to log out?");
    if (!confirmed) {
        return;
    }

    try {
        await signOut(auth);
    } catch (error) {
        console.error("Firebase sign-out failed:", error);
    }

    logoutForm.submit();
});
