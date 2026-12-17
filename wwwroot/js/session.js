export function bindRoleToggle() {
    const hidden = document.getElementById("accountRole");
    const options = document.querySelectorAll(".role-option");

    options.forEach((button) => {
        button.addEventListener("click", () => {
            options.forEach((option) => {
                option.classList.toggle("is-selected", option === button);
            });

            if (hidden) {
                hidden.value = button.dataset.role ?? "";
            }
        });
    });
}

export function selectedRole() {
    return document.getElementById("accountRole")?.value || "";
}

export async function postSession(idToken, extras = {}) {
    const antiForgeryToken = document.querySelector(
        'input[name="__RequestVerificationToken"]')?.value;

    const response = await fetch("/Account/Session", {
        method: "POST",
        headers: {
            "Content-Type": "application/json",
            RequestVerificationToken: antiForgeryToken ?? ""
        },
        body: JSON.stringify({
            idToken,
            ...extras
        })
    });

    const data = await response.json().catch(() => ({}));

    if (!response.ok) {
        throw new Error(data.error ?? "Unable to start a session.");
    }

    return data;
}

export function showMessage(element, message) {
    element.textContent = message;
}
