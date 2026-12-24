FROM jenkins/jenkins:lts-jdk21
USER root
RUN apt-get update && apt-get install -y --no-install-recommends cmake ninja-build g++ python3-venv libicu-dev && rm -rf /var/lib/apt/lists/* \
    && curl -fsSLo /tmp/dotnet-install.sh https://dot.net/v1/dotnet-install.sh \
    && bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /usr/share/dotnet && ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet
USER jenkins
RUN jenkins-plugin-cli --plugins workflow-aggregator git junit configuration-as-code job-dsl
ENV JAVA_OPTS="-Djenkins.install.runSetupWizard=false -Dhudson.plugins.git.GitSCM.ALLOW_LOCAL_CHECKOUT=true" \
    CASC_JENKINS_CONFIG=/usr/share/jenkins/jenkins.yaml \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
COPY jenkins.yaml /usr/share/jenkins/jenkins.yaml
