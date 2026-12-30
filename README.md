# MotionInsight

**AI-assisted motion diagnostics and virtual optical calibration**

MotionInsight is a Windows desktop prototype for exploring machine motion, detecting abnormal telemetry and comparing spatial calibration strategies. It combines C#/.NET engineering, Python-based machine learning, numerical optimization and interactive 3D visualization.

All motion signals, optical marks and calibration measurements are synthetic. The application is a research and engineering demonstration, not a certified controller, a physical-hardware benchmark or a production safety system.

## What it does

- Simulates commanded and actual machine trajectories with configurable normal and fault scenarios (position drift, mechanical vibration and feed-rate anomalies).
- Displays interactive 3D trajectories, telemetry plots and anomaly overlays in a WPF desktop interface.
- Detects anomalies using a hybrid Isolation Forest and robust statistical envelope, calibrated on independent normal sequences.
- Exchanges structured JSON between C# and Python through a local subprocess, with asynchronous execution, timeout handling, input/output validation and error reporting.
- Simulates optical mark acquisition, image processing and subpixel measurement, then compares linear interpolation, RBF interpolation and Gaussian-process calibration.
- Visualizes spatial estimates, uncertainty and adaptive measurement recommendations. Includes fixed-budget comparison and progressive calibration decision support.

## Calibration visualization

![Synthetic calibration maps: estimated displacement, posterior uncertainty and acquisition score](calibration_maps.png)

The map displays an example from simulation only. The proposed next measurement is a recommendation, not a physical acquisition.

## Architecture

```mermaid
flowchart LR
    A["C# WPF application"] --> B["Core telemetry simulator"]
    B --> A
    A -->|"JSON over stdin"| C["Python anomaly detector"]
    C -->|"JSON over stdout"| A
    A --> D["3D motion and telemetry visualization"]
    A --> E["Python virtual calibration tools"]
    E --> F["Synthetic calibration results and images"]
    F --> A
```

| Component | Purpose |
| --- | --- |
| `src/MotionInsight.App` | WPF application, visualization and Python integration |
| `src/MotionInsight.Core` | Telemetry models, simulation and diagnostic metrics |
| `src/MotionInsight.AI` | Python detector, optical measurement and calibration algorithms |
| `tests/MotionInsight.Core.Tests` | xUnit tests for the simulator and diagnostic metrics |

## Getting started

### Prerequisites

- Windows 10 or 11 (WPF desktop client)
- .NET 10 SDK
- Python 3.11
- Git (optional)

Run the following commands in PowerShell, from the repository root:

```powershell
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install --upgrade pip
.\.venv\Scripts\python.exe -m pip install -r src/MotionInsight.AI/requirements.txt
dotnet restore MotionInsight.sln
dotnet run --project src/MotionInsight.App/MotionInsight.App.csproj
```

The application expects the virtual environment at `.venv\Scripts\python.exe`, relative to the repository root. If the Python launcher is unavailable, use a local Python 3.11 installation to create the same directory.

Select a motion scenario and click **Run AI Analysis**. Open **Calibration Studio** to explore the bundled virtual optical calibration benchmark. All bundled images and result files are synthetic.

For closer reproduction of the original calibration results, `src/MotionInsight.AI/requirements-original.txt` records the versions found in the original Windows environment. If those package versions are not available, use the standard requirements and regenerate the synthetic benchmark:

```powershell
.\.venv\Scripts\python.exe src/MotionInsight.AI/visual_calibration.py
```

The precomputed optical replay may differ across library versions. Regenerate the benchmark if the replay verification reports a mismatch.

## Testing

Run the C# unit tests and Python detector smoke test:

```powershell
dotnet test tests/MotionInsight.Core.Tests/MotionInsight.Core.Tests.csproj
.\.venv\Scripts\python.exe src/MotionInsight.AI/test_detector.py
```

### Example smoke-test result

An independent synthetic run of 1,000 samples with an injected position-error interval produced:

| Metric | Result |
| --- | ---: |
| Samples | 1,000 |
| Flagged samples | 213 |
| Injected-fault detection rate | 100.00% |
| Flag rate for normal samples outside the excluded temporal tail | 0.51% |

The detector uses 12 normal training sequences and 4 independent normal calibration sequences. These results are from one reproducible synthetic smoke test; they do not establish performance on physical machinery or unseen operational data.

## Technologies

C#, .NET 10, WPF, HelixToolkit, ScottPlot, Python, NumPy, scikit-learn, SciPy, OpenCV, JSON and xUnit.

## Project scope

This portfolio prototype demonstrates application architecture, numerical simulation, machine learning evaluation, software integration, and visualization. It does not use proprietary motion hardware, commercial customer data, or a large language model. It is intended for demonstration and learning, not direct control of industrial equipment.
