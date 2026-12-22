import 'expo-router/entry';

// The system starts the app without screens for background work, and expo-router only loads the root layout with a screen:
// the task has to be defined here, or its event never reaches it.
import './src/features/cameraUpload';
