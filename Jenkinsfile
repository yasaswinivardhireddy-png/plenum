// Checks the parts of the platform that need no database, and packages the services.
// CI runs this file on a real Jenkins: see deploy/jenkins.
pipeline {
    agent any

    options {
        timeout(time: 40, unit: 'MINUTES')
        disableConcurrentBuilds()
        buildDiscarder(logRotator(numToKeepStr: '20'))
    }

    parameters {
        booleanParam(name: 'PUBLISH', defaultValue: false, description: 'Build the container images and push them')
        string(name: 'REGISTRY', defaultValue: 'registry.example.com/plenum', description: 'Where the images go')
    }

    stages {
        stage('Check') {
            parallel {
                stage('Firmware') {
                    steps {
                        sh 'cmake -S firmware -B out/firmware -G Ninja && cmake --build out/firmware'
                        sh 'ctest --test-dir out/firmware --output-on-failure --output-junit junit.xml'
                    }
                    post { always { junit 'out/firmware/junit.xml' } }
                }
                stage('Platform') {
                    steps {
                        dir('platform') {
                            sh 'dotnet build -c Release Plenum.slnx'
                            sh 'dotnet run -c Release --no-build --project tests/Plenum.UnitTests -- -junit "$WORKSPACE/out/unit-tests.xml"'
                        }
                    }
                    post { always { junit 'out/unit-tests.xml' } }
                }
                stage('Agent') {
                    steps {
                        dir('agent') {
                            sh 'python3 -m venv .venv && .venv/bin/pip install --quiet -e ".[dev]"'
                            sh '.venv/bin/pytest -q --junitxml=../out/agent-tests.xml'
                        }
                    }
                    post { always { junit 'out/agent-tests.xml' } }
                }
            }
        }
        stage('Package') {
            steps {
                dir('platform') {
                    sh 'for service in Api Ingest Edge; do dotnet publish src/Plenum.$service -c Release -o "../out/$service"; done'
                }
                sh 'tar -czf services.tar.gz -C out Api Ingest Edge'
                archiveArtifacts artifacts: 'services.tar.gz', fingerprint: true
            }
        }
        stage('Publish') {
            when { expression { params.PUBLISH } }
            steps {
                sh '''
                    for service in api ingest edge; do
                        docker build -f platform/Dockerfile --target "$service" -t "$REGISTRY/$service:$GIT_COMMIT" .
                        docker push "$REGISTRY/$service:$GIT_COMMIT"
                    done
                '''
            }
        }
    }
}
