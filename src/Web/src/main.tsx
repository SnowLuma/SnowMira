import { createRoot } from 'react-dom/client';
import { App } from './App';
import { OperationProvider } from './operations';
import './app.css';

createRoot(document.body).render(<OperationProvider><App/></OperationProvider>);
