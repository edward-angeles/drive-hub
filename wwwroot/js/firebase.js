import { initializeApp } from "https://www.gstatic.com/firebasejs/11.10.0/firebase-app.js";
import {
    createUserWithEmailAndPassword,
    getAuth,
    sendPasswordResetEmail,
    signInWithEmailAndPassword,
    signOut,
    updateProfile
} from "https://www.gstatic.com/firebasejs/11.10.0/firebase-auth.js";

const readMeta = (name) =>
    document.querySelector(`meta[name="${name}"]`)?.content ?? "";

const firebaseConfig = {
    apiKey: readMeta("firebase-api-key"),
    authDomain: readMeta("firebase-auth-domain"),
    projectId: readMeta("firebase-project-id"),
    storageBucket: readMeta("firebase-storage-bucket"),
    messagingSenderId: readMeta("firebase-messaging-sender-id"),
    appId: readMeta("firebase-app-id"),
    measurementId: readMeta("firebase-measurement-id")
};

const firebaseApp = initializeApp(firebaseConfig);
const auth = getAuth(firebaseApp);

export {
    auth,
    createUserWithEmailAndPassword,
    sendPasswordResetEmail,
    signInWithEmailAndPassword,
    signOut,
    updateProfile
};
